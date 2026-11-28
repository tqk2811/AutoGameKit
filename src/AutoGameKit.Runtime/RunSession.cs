using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using Keys = AutoGameKit.Device.Enums.DeviceKey;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Executors;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Stuck;
using AutoGameKit.Vision.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime;

/// <summary>
/// One run of a <see cref="CompiledProject"/> on ONE device: its own variables, module call stack, step
/// history and current position. Many sessions of the same project run in parallel (one per device,
/// see <see cref="RunCoordinator"/>); they share nothing but the immutable project and the services.
/// <para>
/// Flow: start at the entry of the project graph; each step runs the node's executor and follows the
/// edge of the returned branch. <c>flow.callModule</c> pushes the module (its result comes back as the
/// branch of the calling node), <c>flow.return</c> pops it. A branch without edge ends the run when it is
/// a result of the project graph; inside a module, or when it is <c>timeout</c>/<c>stuck</c>, it is stuck.
/// </para>
/// <para>
/// Stuck (unconnected branch, endless loop, no progress, command error without <c>failure</c> edge):
/// the <see cref="IStuckHandler"/> is asked; an unresolved stuck leaves modules until a calling node has
/// a connected <c>stuck</c> branch, else the session ends <see cref="SessionState.Stuck"/>. The handler is asked
/// at most <see cref="RunOptions.MaxStuckAttemptsPerNode"/> times per node between two real progress events, at most
/// <see cref="RunOptions.MaxStuckHandlerCalls"/> times per window (one more stuck ends the session), and each call is
/// bounded by <see cref="RunOptions.StuckHandlerTimeout"/>. A replay that fails on a live device counts as unresolved.
/// A handler that is also an <see cref="IStuckOutcomeObserver"/> is told what became of each resolution it returned.
/// </para>
/// <para>Events are raised on the session's own thread; handlers must be quick and must marshal to the UI themselves.</para>
/// <para>The device is not owned: the session never disposes it.</para>
/// </summary>
public sealed class RunSession
{
    private readonly ExecutorRegistry _executors;
    private readonly ILogger _logger;
    private readonly ProgressMonitor _progress;
    private readonly CancellationTokenSource _stopSource = new();
    private readonly CancellationTokenSource _lostSource = new();
    private readonly Lock _sync = new();
    private readonly List<CallFrame> _stack = [];
    private TaskCompletionSource? _resume;
    private SessionState _state = SessionState.Pending;
    private int _started;
    private long _sequence;
    // Stuck handler calls per node key since the last real progress (session thread only).
    private readonly Dictionary<string, int> _stuckAttempts = new(StringComparer.Ordinal);
    // When the stuck handler was called, for the per-window cap (session thread only).
    private readonly Queue<DateTimeOffset> _handlerCalls = new();
    private readonly StuckDetectionSettings _detection;
    private (string? Module, string NodeId)? _current;
    // Resolution applied whose outcome is not reported yet (session thread only).
    private PendingOutcome? _pendingOutcome;

    public RunSession(CompiledProject project, IDevice device, ExecutorRegistry executors,
        RuntimeServices? services = null, RunOptions? options = null)
    {
        Project = project ?? throw new ArgumentNullException(nameof(project));
        Device = device ?? throw new ArgumentNullException(nameof(device));
        _executors = executors ?? throw new ArgumentNullException(nameof(executors));
        // A run must never stop halfway on a node nobody can execute: check all of them up front.
        executors.EnsureCovers(project);
        Services = services ?? new RuntimeServices();
        Options = options ?? RunOptions.Default;
        Id = Guid.NewGuid().ToString("N");
        History = new RunHistory(Options.HistoryCapacity);
        Variables = new VariableScope(null, project.Project.Variables);
        Screens = BuildScreens(project.Project, Services.Vision);
        AiBudget = Services.AiLimiter.GetBudget(device.Info.Key);
        DesignResolution = ReadResolution(project.Project);
        _logger = Services.LoggerFactory.CreateLogger($"AutoGameKit.Runtime.Session[{device.Info.Key}]");
        _progress = new ProgressMonitor(Services.TimeProvider, Options.MaxCycleLength, Options.SameScreenMaxBits);
        _detection = StuckDetectionSettings.Read(project.Project, Options);
    }

    public string Id { get; }

    public IDevice Device { get; }

    public string DeviceKey => Device.Info.Key;

    public CompiledProject Project { get; }

    public RuntimeServices Services { get; }

    public RunOptions Options { get; }

    public RunHistory History { get; }

    /// <summary>Session globals (project variables); module locals live only while the module runs.</summary>
    public VariableScope Variables { get; }

    public SessionState State
    {
        get
        {
            lock (_sync)
                return _state;
        }
    }

    /// <summary>Node being run (or about to run) now; null before the start and after the end.</summary>
    public (string? Module, string NodeId)? Current
    {
        get
        {
            lock (_sync)
                return _current;
        }
    }

    /// <summary>Set when the run ended.</summary>
    public RunResult? Result { get; private set; }

    public bool IsPauseRequested
    {
        get
        {
            lock (_sync)
                return _resume is not null;
        }
    }

    internal IReadOnlyDictionary<string, ScreenDefinition> Screens { get; }

    internal IAiCallBudget AiBudget { get; }

    /// <summary>Project setting <c>resolution</c>: the screen size points in the graph were picked on.</summary>
    internal Size? DesignResolution { get; }

    /// <summary>A step is about to run: the Editor highlights it.</summary>
    public event EventHandler<StepEventArgs>? StepStarted;

    /// <summary>A step ended (its record is in <see cref="StepEventArgs.Record"/>).</summary>
    public event EventHandler<StepEventArgs>? StepCompleted;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    /// <summary>A stuck was handled (whatever the outcome): what happened and what the handler decided.</summary>
    public event EventHandler<StuckEventArgs>? StuckHandled;

    /// <summary>Pauses before the next step (a running step finishes first).</summary>
    public void Pause()
    {
        lock (_sync)
            _resume ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Resume()
    {
        TaskCompletionSource? resume;
        lock (_sync)
        {
            resume = _resume;
            _resume = null;
        }
        resume?.TrySetResult();
    }

    /// <summary>Stops the run: the running step is cancelled and <see cref="RunAsync"/> returns <see cref="SessionState.Stopped"/>.</summary>
    public void Stop()
    {
        try
        {
            _stopSource.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        Resume();
    }

    /// <summary>Runs to the end. Never throws for command or device failures: the outcome is in the result. Runs once.</summary>
    public async Task<RunResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A session runs only once; create a new one.");
        Stopwatch watch = Stopwatch.StartNew();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopSource.Token, _lostSource.Token);
        using ScreenCache screen = new(Device);
        Device.Disconnected += OnDisconnected;
        RunResult result;
        try
        {
            SetState(SessionState.Running);
            if (!Device.IsAlive)
                throw new DeviceLostException();
            (SessionState state, string? value, string? message) = await RunLoopAsync(screen, linked.Token);
            result = Finish(state, value, message, null);
        }
        catch (Exception ex) when (_lostSource.IsCancellationRequested || ex is DeviceLostException || !Device.IsAlive)
        {
            result = Finish(SessionState.DeviceLost, null, "The device disconnected.", ex is DeviceLostException or OperationCanceledException ? null : ex);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            result = Finish(SessionState.Stopped, null, "Stopped.", null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Session {Session} on {Device} failed.", Id, DeviceKey);
            result = Finish(SessionState.Faulted, null, ex.Message, ex);
        }
        finally
        {
            Device.Disconnected -= OnDisconnected;
        }
        if (_pendingOutcome is PendingOutcome pending)
        {
            pending.Outcome ??= StuckOutcome.Unknown;
            await FlushOutcomeAsync();
        }
        result = result with { Elapsed = watch.Elapsed };
        Result = result;
        lock (_sync)
            _current = null;
        SetState(result.State);
        return result;
    }

    // Real progress (module return, CommandContext.ReportProgress): stuck detection and stuck attempts start afresh.
    internal void ReportProgress()
    {
        _progress.MarkProgress();
        _stuckAttempts.Clear();
        if (_pendingOutcome is { Outcome: null } pending)
            pending.Outcome = StuckOutcome.Escaped;
    }

    internal void ExcludeWait(TimeSpan waited) => _progress.ExcludeWait(waited);

    private RunResult Finish(SessionState state, string? value, string? message, Exception? error) => new()
    {
        DeviceKey = DeviceKey,
        State = state,
        Result = value,
        Message = message,
        Error = error,
        Steps = Interlocked.Read(ref _sequence),
    };

    private async Task<(SessionState, string?, string?)> RunLoopAsync(ScreenCache screen, CancellationToken token)
    {
        CompiledGraph root = Project.Graph;
        _stack.Add(new CallFrame(root, Variables, null));
        Transition next = root.EntryNodeId is string entry
            ? Transition.Goto(entry)
            : Transition.End(SessionState.Faulted, null, "The project graph has no entry node.");
        while (true)
        {
            switch (next.Kind)
            {
                case TransitionKind.End:
                    return (next.State, next.Value, next.Message);
                case TransitionKind.Follow:
                    next = await FollowAsync(screen, next.NodeId!, next.Value!, token);
                    continue;
            }

            if (_pendingOutcome is { Outcome: not null })
                await FlushOutcomeAsync();
            await WaitIfPausedAsync(token);
            token.ThrowIfCancellationRequested();
            if (!Device.IsAlive)
                throw new DeviceLostException();
            next = await StepAsync(screen, Top, Top.Graph.Nodes[next.NodeId!], token);
        }
    }

    private CallFrame Top => _stack[^1];

    private bool IsRoot => _stack.Count == 1;

    private async Task<Transition> StepAsync(ScreenCache screen, CallFrame frame, CompiledNode node, CancellationToken token)
    {
        string? module = frame.Graph.Module;
        lock (_sync)
            _current = (module, node.Id);
        Raise(StepStarted, new StepEventArgs(this, module, node.Id, node.Node.Type, null));

        DateTimeOffset startedAt = Services.TimeProvider.GetUtcNow();
        Stopwatch watch = Stopwatch.StartNew();
        string? branch = null;
        string? error = null;
        StuckReason? failure = null;
        try
        {
            branch = await ExecuteAsync(screen, frame, node, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (StepTimeoutException ex)
        {
            error = ex.Message;
            failure = StuckReason.StepTimeout;
        }
        catch (Exception ex) when (!_lostSource.IsCancellationRequested && Device.IsAlive)
        {
            _logger.LogWarning(ex, "{Module}/{Node} ({Type}) failed.", module ?? "<project>", node.Id, node.Node.Type);
            error = ex.Message;
            failure = StuckReason.CommandError;
        }
        // The cached screen survives only commands that cannot change it (or let time pass).
        if (!KeepsScreen(node))
            screen.Invalidate();
        StepRecord record = new()
        {
            Sequence = Interlocked.Increment(ref _sequence),
            StartedAt = startedAt,
            Duration = watch.Elapsed,
            Module = module,
            NodeId = node.Id,
            NodeType = node.Node.Type,
            Branch = branch,
            Error = error,
            ScreenHash = screen.LastHash,
        };
        History.Add(record);
        Raise(StepCompleted, new StepEventArgs(this, module, node.Id, node.Node.Type, record));

        string key = NodeKey(module, node.Id);
        if (_pendingOutcome is { Outcome: null } pending)
        {
            if (pending.NeedsConfirmation)
            {
                // An endless loop or no progress: running on proves nothing (the node may run its connected branch
                // straight back into the loop). Escaped only on a screen different from the stuck one or after
                // EscapeSteps steps without a new stuck; real progress (ReportProgress) settles it earlier.
                pending.StepsSinceApplied++;
                if ((pending.StuckScreen is ulong stuckScreen && screen.LastHash is ulong now && !_progress.IsSameScreen(stuckScreen, now))
                    || pending.StepsSinceApplied >= EscapeSteps)
                {
                    pending.Outcome = StuckOutcome.Escaped;
                }
            }
            // The node a resolution led to went on normally: the stuck is behind.
            else if (pending.TargetKey is string target && target == key && failure is null
                && branch is not null && !IsStuckBranch(node, branch) && frame.Graph.TryGetNext(node.Id, branch, out _))
            {
                pending.Outcome = StuckOutcome.Escaped;
            }
        }

        if (failure is StuckReason reason)
        {
            // A failing command goes to its failure (or timeout) edge when the graph has one.
            string fallback = reason == StuckReason.StepTimeout ? BranchIds.Timeout : BranchIds.Failure;
            if (frame.Graph.TryGetNext(node.Id, fallback, out string? to))
                return Transition.Goto(to);
            return await HandleStuckAsync(screen, reason, node, null, error!, token);
        }

        if (node.Node.Type == ReturnCommand.Id)
        {
            if (IsRoot)
                return Transition.End(SessionState.Completed, branch, null);
            string caller = frame.CallerNodeId!;
            _stack.RemoveAt(_stack.Count - 1);
            ReportProgress();
            return Transition.Follow(caller, branch!);
        }

        if (node.Node.Type == CallModuleCommand.Id)
            return await EnterModuleAsync(screen, node, node.CalledModule, token);

        StuckDetectionSettings.Limits limits = _detection.For(module, node.Id);
        _progress.ObserveScreen(screen.LastHash);
        if (IsCycleNode(node))
        {
            if (limits.MaxCycleRepeats <= 0)
            {
                _progress.ResetCycle();
            }
            else
            {
                (int repeats, int length) = _progress.Count(key);
                if (repeats >= Math.Max(2, limits.MaxCycleRepeats))
                {
                    _progress.Restart();
                    return await HandleStuckAsync(screen, StuckReason.RepeatedState, node, branch,
                        length == 1
                            ? $"'{node.Id}' ran {repeats} times in a row on the same screen."
                            : $"A cycle of {length} nodes ending at '{node.Id}' ran {repeats} times in a row on the same screen.", token);
                }
            }
        }
        if (limits.NoProgressTimeout is TimeSpan limit && _progress.SinceProgress > limit)
        {
            _progress.Restart();
            return await HandleStuckAsync(screen, StuckReason.NoProgress, node, branch,
                $"No progress for {limit.TotalSeconds:0} s.", token);
        }
        return Transition.Follow(node.Id, branch!);
    }

    // Steps without a new stuck that confirm a resolution of an endless loop or no progress (see RunOptions.StuckEscapeSteps).
    private int EscapeSteps => Options.StuckEscapeSteps > 0
        ? Options.StuckEscapeSteps
        : Math.Max(1, Options.MaxCycleLength) * Math.Max(2, Options.MaxCycleRepeats);

    private static bool NeedsEscapeConfirmation(StuckReason reason) => reason is StuckReason.RepeatedState or StuckReason.NoProgress;

    private static string NodeKey(string? module, string nodeId) => (module ?? "") + "/" + nodeId;

    // Pure computation does not act on the device: it is never what an endless loop is stuck on.
    private static bool IsCycleNode(CompiledNode node)
        => node.Definition.Group != CommandGroups.Data
            && node.Node.Type is not (Commands.Control.IfCommand.Id or Commands.Control.LoopCommand.Id)
            && !ExecutorRegistry.EngineCommands.Contains(node.Node.Type);

    private async Task<string> ExecuteAsync(ScreenCache screen, CallFrame frame, CompiledNode node, CancellationToken token)
    {
        switch (node.Node.Type)
        {
            case EntryCommand.Id:
                return BranchIds.Next;
            case ReturnCommand.Id:
                return node.Parameters.TryGetValue(ReturnCommand.ResultParameter, out JsonElement result) && result.ValueKind == JsonValueKind.String
                    ? result.GetString()!
                    : BranchIds.Success;
            case CallModuleCommand.Id:
                return BranchIds.Next;
        }
        ICommandExecutor executor = _executors.TryGet(node.Node.Type, out ICommandExecutor? found)
            ? found
            : throw new InvalidOperationException($"No executor for '{node.Node.Type}'.");

        using CancellationTokenSource? timeout = Options.StepTimeout is TimeSpan limit
            ? new CancellationTokenSource(limit, Services.TimeProvider)
            : null;
        using CancellationTokenSource? linked = timeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        CommandContext context = new(this, screen, node, frame.Graph.Module, frame.Scope, frame.NodeState, _logger, linked?.Token ?? token);
        try
        {
            string branch = await executor.ExecuteAsync(context);
            return string.IsNullOrEmpty(branch)
                ? throw new InvalidOperationException($"Executor of '{node.Node.Type}' returned no branch.")
                : branch;
        }
        catch (OperationCanceledException) when (timeout is { IsCancellationRequested: true } && !token.IsCancellationRequested)
        {
            throw new StepTimeoutException($"'{node.Id}' ran longer than {Options.StepTimeout!.Value.TotalSeconds:0} s.");
        }
    }

    // Calls a module from `caller`: its result comes back as a branch of `caller`.
    private async Task<Transition> EnterModuleAsync(ScreenCache screen, CompiledNode caller, CompiledGraph? module, CancellationToken token)
    {
        if (module is null)
            return await HandleStuckAsync(screen, StuckReason.InvalidFlow, caller, null, $"'{caller.Id}' calls a module that does not exist.", token);
        if (_stack.Count > Options.MaxCallDepth)
            return await HandleStuckAsync(screen, StuckReason.InvalidFlow, caller, null, $"Module calls nest deeper than {Options.MaxCallDepth}.", token);
        string? start = module.EntryNodeId;
        if (start is null || !module.Nodes.ContainsKey(start))
            return await HandleStuckAsync(screen, StuckReason.InvalidFlow, caller, null, $"Module '{module.Module}' has no node '{start ?? "<entry>"}'.", token);
        PushModule(module, caller.Id);
        return Transition.Goto(start);
    }

    private void PushModule(CompiledGraph module, string callerNodeId)
    {
        IEnumerable<VariableDefinition> locals = Project.Project.Modules.TryGetValue(module.Module!, out ModuleModel? model) ? model.Variables : [];
        _stack.Add(new CallFrame(module, new VariableScope(Variables, locals), callerNodeId));
    }

    private async Task<Transition> FollowAsync(ScreenCache screen, string fromNodeId, string branch, CancellationToken token)
    {
        CallFrame frame = Top;
        if (frame.Graph.TryGetNext(fromNodeId, branch, out string? to))
            return Transition.Goto(to);
        CompiledNode node = frame.Graph.Nodes[fromNodeId];
        if (IsRoot && !IsStuckBranch(node, branch))
            return Transition.End(SessionState.Completed, branch, null);
        return await HandleStuckAsync(screen, StuckReason.UnconnectedBranch, node, branch,
            $"Branch '{branch}' of '{fromNodeId}' is not connected.", token);
    }

    private static bool KeepsScreen(CompiledNode node)
        => node.Definition.Group is CommandGroups.Recognition or CommandGroups.Data
            || node.Node.Type is Commands.Control.IfCommand.Id or Commands.Control.LoopCommand.Id
            || ExecutorRegistry.EngineCommands.Contains(node.Node.Type);

    private bool IsStuckBranch(CompiledNode node, string branch)
    {
        if (branch is BranchIds.Stuck or BranchIds.Timeout)
            return true;
        IReadOnlyList<BranchDefinition>? branches = node.Definition.GetBranches(node.Node, Project.Project);
        return branches?.Any(x => x.Id == branch && x.UnconnectedMeansStuck) == true;
    }

    private async Task<Transition> HandleStuckAsync(ScreenCache screen, StuckReason reason, CompiledNode node, string? branch, string message,
        CancellationToken token)
    {
        CallFrame frame = Top;
        string key = NodeKey(frame.Graph.Module, node.Id);
        if (_pendingOutcome is PendingOutcome previous)
        {
            // A loop or no progress again before the escape was confirmed is the same stuck, wherever in the loop it is reported.
            previous.Outcome ??= key == previous.NodeKey || key == previous.TargetKey
                || (previous.NeedsConfirmation && NeedsEscapeConfirmation(reason))
                    ? StuckOutcome.StuckAgain
                    : StuckOutcome.Unknown;
            await FlushOutcomeAsync();
        }
        int attempt = _stuckAttempts.GetValueOrDefault(key);
        _stuckAttempts[key] = attempt + 1;

        StuckResolution resolution;
        bool capReached = false;
        bool asked = false;
        StuckContext context = await CreateStuckContextAsync(screen, reason, node, branch, message, attempt, token);
        ulong? stuckScreen = screen.LastHash;
        try
        {
            if (attempt >= Options.MaxStuckAttemptsPerNode)
            {
                resolution = StuckResolution.Unresolved($"Gave up after {attempt} attempts.");
            }
            else if (!TryTakeHandlerCall())
            {
                capReached = true;
                resolution = StuckResolution.Unresolved(
                    $"The stuck handler was already called {Options.MaxStuckHandlerCalls} times in {Options.StuckHandlerCallWindow.TotalMinutes:0} min.");
            }
            else
            {
                SetState(SessionState.HandlingStuck);
                try
                {
                    asked = true;
                    resolution = await CallStuckHandlerAsync(context, token);
                }
                finally
                {
                    SetState(SessionState.Running);
                }
            }
        }
        finally
        {
            context.Frame?.Dispose();
        }

        StuckContext reported = context with { Frame = null };
        History.Add(new StepRecord
        {
            Sequence = Interlocked.Increment(ref _sequence),
            StartedAt = Services.TimeProvider.GetUtcNow(),
            Duration = TimeSpan.Zero,
            Module = frame.Graph.Module,
            NodeId = node.Id,
            NodeType = node.Node.Type,
            Branch = branch,
            Stuck = $"{reason}: {message} -> {resolution.Kind}{(resolution.Note is null ? "" : " (" + resolution.Note + ")")}",
            ScreenHash = screen.LastHash,
        });
        Raise(StuckHandled, new StuckEventArgs(this, reported, resolution));
        _progress.Restart();
        if (capReached)
            return Transition.End(SessionState.Stuck, null, $"{message} {resolution.Note}");
        if (asked && Services.StuckHandler is IStuckOutcomeObserver
            && resolution.Kind is StuckResolutionKind.Retry or StuckResolutionKind.JumpTo or StuckResolutionKind.ExitModule)
        {
            _pendingOutcome = new PendingOutcome(reported, resolution, key)
            {
                NeedsConfirmation = NeedsEscapeConfirmation(reason),
                StuckScreen = stuckScreen,
            };
        }
        return await ApplyAsync(screen, resolution, node, message, token);
    }

    // Sliding-window cap on stuck handler calls: false when the window is full.
    private bool TryTakeHandlerCall()
    {
        if (Options.MaxStuckHandlerCalls <= 0)
            return true;
        DateTimeOffset now = Services.TimeProvider.GetUtcNow();
        while (_handlerCalls.Count > 0 && _handlerCalls.Peek() <= now - Options.StuckHandlerCallWindow)
            _handlerCalls.Dequeue();
        if (_handlerCalls.Count >= Options.MaxStuckHandlerCalls)
            return false;
        _handlerCalls.Enqueue(now);
        return true;
    }

    // Never throws but for the session's own cancellation: a failing, hanging or late handler is unresolved.
    // The handler gets its own clone of the frame; that clone and the timeout token sources are disposed only when
    // the handler's task really ends, so a handler abandoned by the timeout never touches a disposed object.
    private async Task<StuckResolution> CallStuckHandlerAsync(StuckContext context, CancellationToken token)
    {
        TimeSpan? limit = Options.StuckHandlerTimeout;
        CancellationTokenSource? timeout = limit is TimeSpan t ? new CancellationTokenSource(t, Services.TimeProvider) : null;
        CancellationTokenSource? linked = timeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        Frame? frame = context.Frame?.Clone();
        void Release()
        {
            frame?.Dispose();
            linked?.Dispose();
            timeout?.Dispose();
        }
        Task<StuckResolution>? call = null;
        try
        {
            call = Services.StuckHandler.HandleAsync(context with { Frame = frame }, linked?.Token ?? token);
            // WaitAsync also covers a handler that ignores its token.
            StuckResolution? resolution = limit is TimeSpan wait
                ? await call.WaitAsync(wait, Services.TimeProvider, token)
                : await call;
            return resolution ?? StuckResolution.Unresolved();
        }
        catch (Exception ex) when (!token.IsCancellationRequested
            && (ex is TimeoutException || (ex is OperationCanceledException && timeout is { IsCancellationRequested: true })))
        {
            _logger.LogWarning("The stuck handler did not answer within {Seconds:0} s.", limit!.Value.TotalSeconds);
            ObserveAbandoned(call);
            return StuckResolution.Unresolved($"Stuck handler timed out after {limit.Value.TotalSeconds:0} s.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            _logger.LogError(ex, "The stuck handler failed.");
            return StuckResolution.Unresolved($"Stuck handler failed: {ex.Message}");
        }
        finally
        {
            if (call is null || call.IsCompleted)
                Release();
            else
                _ = call.ContinueWith(_ => Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    // A handler left behind by the timeout may still fail later: observe it so the error is not unobserved.
    private static void ObserveAbandoned(Task? call)
        => call?.ContinueWith(static x => _ = x.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    private async Task<StuckContext> CreateStuckContextAsync(ScreenCache screen, StuckReason reason, CompiledNode node, string? branch,
        string message, int attempt, CancellationToken token)
    {
        Frame? frame = null;
        try
        {
            frame = (await screen.GetFrameAsync(true, token)).Clone();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Capturing the stuck screen failed.");
        }
        return new StuckContext
        {
            SessionId = Id,
            DeviceKey = DeviceKey,
            ProjectName = Project.Project.Name,
            ProjectDirectory = Project.ProjectDirectory,
            Revision = Project.Revision,
            Reason = reason,
            Message = message,
            Module = Top.Graph.Module,
            NodeId = node.Id,
            NodeType = node.Node.Type,
            AvailableNodes = Top.Graph.Nodes.Keys.ToList(),
            Branch = branch,
            CallStack = _stack.Skip(1).Select(x => x.Graph.Module!).ToList(),
            Frame = frame,
            RecentSteps = History.Recent(Options.StuckContextSteps),
            Variables = Top.Scope.Snapshot(),
            Attempt = attempt,
            AiBudget = AiBudget,
        };
    }

    private async Task<Transition> ApplyAsync(ScreenCache screen, StuckResolution resolution, CompiledNode node, string message,
        CancellationToken token)
    {
        switch (resolution.Kind)
        {
            case StuckResolutionKind.Stop:
                return Transition.End(SessionState.Stopped, null, resolution.Note ?? message);
            case StuckResolutionKind.Retry:
                if (!await TryReplayAsync(screen, resolution, token))
                    break;
                SetOutcomeTarget(resolution, Top.Graph.Module, node.Id);
                return Transition.Goto(node.Id);
            case StuckResolutionKind.JumpTo when resolution.Module is null:
                if (resolution.NodeId is null || !Top.Graph.Nodes.ContainsKey(resolution.NodeId))
                    break;
                if (!await TryReplayAsync(screen, resolution, token))
                    break;
                SetOutcomeTarget(resolution, Top.Graph.Module, resolution.NodeId);
                return Transition.Goto(resolution.NodeId);
            case StuckResolutionKind.JumpTo:
            {
                // Tail call: the target module replaces the stuck one, called by the same caller. In the project
                // graph there is no module to replace: the target is called from the stuck node instead.
                if (!Project.Modules.TryGetValue(resolution.Module, out CompiledGraph? module))
                    break;
                string? start = resolution.NodeId ?? module.EntryNodeId;
                if (start is null || !module.Nodes.ContainsKey(start))
                    break;
                if (!await TryReplayAsync(screen, resolution, token))
                    break;
                SetOutcomeTarget(resolution, module.Module, start);
                if (IsRoot)
                {
                    PushModule(module, node.Id);
                    return Transition.Goto(start);
                }
                string caller = Top.CallerNodeId!;
                _stack.RemoveAt(_stack.Count - 1);
                PushModule(module, caller);
                return Transition.Goto(start);
            }
            case StuckResolutionKind.ExitModule when resolution.Result is not null:
            {
                if (!await TryReplayAsync(screen, resolution, token))
                    break;
                if (IsRoot)
                {
                    if (_pendingOutcome is { Outcome: null } done && ReferenceEquals(done.Resolution, resolution))
                        done.Outcome = StuckOutcome.Escaped;
                    return Transition.End(SessionState.Completed, resolution.Result, resolution.Note);
                }
                // Leaving the module with a result is a module return: real progress (Escaped), like flow.return.
                string caller = Top.CallerNodeId!;
                _stack.RemoveAt(_stack.Count - 1);
                ReportProgress();
                return Transition.Follow(caller, resolution.Result);
            }
        }

        // Unresolved (or a resolution pointing nowhere, or whose replay failed): leave modules until a caller handles "stuck".
        if (_pendingOutcome is { Outcome: null } failed && ReferenceEquals(failed.Resolution, resolution))
        {
            failed.Outcome = StuckOutcome.ReplayFailed;
            await FlushOutcomeAsync();
        }
        while (!IsRoot)
        {
            string caller = Top.CallerNodeId!;
            _stack.RemoveAt(_stack.Count - 1);
            if (Top.Graph.TryGetNext(caller, BranchIds.Stuck, out string? to))
                return Transition.Goto(to);
        }
        return Transition.End(SessionState.Stuck, null, message);
    }

    // The node the applied resolution leads to: running it normally there means the stuck was escaped.
    private void SetOutcomeTarget(StuckResolution resolution, string? module, string nodeId)
    {
        if (_pendingOutcome is { Outcome: null } pending && ReferenceEquals(pending.Resolution, resolution))
            pending.TargetKey = NodeKey(module, nodeId);
    }

    // Reports a settled outcome to the observer. Never throws and holds the session at most StuckOutcomeTimeout:
    // a late observer is abandoned (its token cancelled), a failing one logged. Not tied to the session token, so the
    // outcome of a stopped session is still reported.
    private async Task FlushOutcomeAsync()
    {
        if (_pendingOutcome is not { Outcome: StuckOutcome outcome } pending)
            return;
        _pendingOutcome = null;
        // A zero or negative StuckOutcomeTimeout turns outcome reporting off.
        if (Services.StuckHandler is not IStuckOutcomeObserver observer || Options.StuckOutcomeTimeout <= TimeSpan.Zero)
            return;
        TimeSpan limit = Options.StuckOutcomeTimeout;
        CancellationTokenSource timeout = new(limit, Services.TimeProvider);
        Task? call = null;
        try
        {
            call = observer.OnOutcomeAsync(pending.Context, pending.Resolution, outcome, timeout.Token);
            await call.WaitAsync(limit, Services.TimeProvider);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("The stuck outcome observer did not return within {Seconds:0.#} s.", limit.TotalSeconds);
            timeout.Cancel();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The stuck outcome observer failed ({Outcome}).", outcome);
        }
        finally
        {
            ObserveAbandoned(call);
            if (call is null || call.IsCompleted)
                timeout.Dispose();
            else
                _ = call.ContinueWith(_ => timeout.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    // A replay failing on a live device is a failed attempt (false); a lost device or a stop propagates.
    private async Task<bool> TryReplayAsync(ScreenCache screen, StuckResolution resolution, CancellationToken token)
    {
        try
        {
            await ReplayAsync(screen, resolution, token);
            return true;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && !_lostSource.IsCancellationRequested && Device.IsAlive)
        {
            _logger.LogWarning(ex, "Replaying the stuck resolution failed.");
            screen.Invalidate();
            return false;
        }
    }

    private async Task ReplayAsync(ScreenCache screen, StuckResolution resolution, CancellationToken token)
    {
        if (resolution.Actions.Count == 0)
            return;
        // Points are normalized 0..1 (see ReplayAction): map them onto this device's screen.
        Size size = await Device.GetScreenSizeAsync(token);
        Point ToScreen(double x, double y) => new(ToPixel(x, size.Width), ToPixel(y, size.Height));
        IAndroidDevice? android = Device as IAndroidDevice;
        foreach (ReplayAction action in resolution.Actions)
        {
            TimeSpan duration = TimeSpan.FromMilliseconds(Math.Max(0, action.DurationMs));
            switch (action.Kind)
            {
                case ReplayActionKind.Tap:
                    await Device.TapAsync(ToScreen(action.X, action.Y), token);
                    break;
                case ReplayActionKind.LongPress:
                    await Device.LongPressAsync(ToScreen(action.X, action.Y), duration, token);
                    break;
                case ReplayActionKind.Swipe:
                    await Device.SwipeAsync(ToScreen(action.X, action.Y), ToScreen(action.ToX, action.ToY), duration, token);
                    break;
                case ReplayActionKind.Key when action.Key is DeviceKey key:
                    await Device.KeyAsync(key, token);
                    break;
                case ReplayActionKind.Text when action.Text is not null:
                    await Device.InputTextAsync(action.Text, token);
                    break;
                case ReplayActionKind.Back:
                    await (android is null ? Device.KeyAsync(Keys.Back, token) : android.BackAsync(token));
                    break;
                case ReplayActionKind.Home:
                    await (android is null ? Device.KeyAsync(Keys.AppHome, token) : android.HomeAsync(token));
                    break;
                case ReplayActionKind.Wait:
                    await Task.Delay(duration, Services.TimeProvider, token);
                    break;
            }
        }
        screen.Invalidate();
    }

    // Normalized coordinate (clamped to 0..1, NaN = 0) to a pixel inside a screen side of `size` pixels.
    internal static int ToPixel(double value, int size)
    {
        if (size <= 0)
            return 0;
        double clamped = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        return Math.Min(size - 1, (int)Math.Round(clamped * size));
    }

    private async Task WaitIfPausedAsync(CancellationToken token)
    {
        Task? wait;
        lock (_sync)
            wait = _resume?.Task;
        if (wait is null)
            return;
        SetState(SessionState.Paused);
        await wait.WaitAsync(token);
        SetState(SessionState.Running);
    }

    private void OnDisconnected(object? sender, EventArgs e)
    {
        try
        {
            _lostSource.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void SetState(SessionState state)
    {
        SessionState previous;
        lock (_sync)
        {
            previous = _state;
            if (previous == state)
                return;
            _state = state;
        }
        Raise(StateChanged, new SessionStateChangedEventArgs(this, previous, state));
    }

    // A failing listener (Editor, logger) must never break the run.
    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null)
            return;
        foreach (EventHandler<T> listener in handler.GetInvocationList().Cast<EventHandler<T>>())
        {
            try
            {
                listener(this, args);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A session event handler failed.");
            }
        }
    }

    private static Size? ReadResolution(ProjectModel project)
        => project.Settings.TryGetValue("resolution", out JsonElement value) && value.ValueKind == JsonValueKind.Object
            && value.TryGetProperty("width", out JsonElement w) && w.TryGetInt32(out int width) && width > 0
            && value.TryGetProperty("height", out JsonElement h) && h.TryGetInt32(out int height) && height > 0
                ? new Size(width, height)
                : null;

    private static Dictionary<string, ScreenDefinition> BuildScreens(ProjectModel project, VisionServices vision)
    {
        Dictionary<string, ScreenDefinition> screens = new(StringComparer.OrdinalIgnoreCase);
        if (project.Settings.TryGetValue("screens", out JsonElement setting) && setting.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty screen in setting.EnumerateObject())
            {
                if (screen.Value.ValueKind != JsonValueKind.Array)
                    continue;
                List<TemplateImage> markers = screen.Value.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(x.GetString()))
                    .Select(x => new TemplateImage { Path = x.GetString()! })
                    .ToList();
                if (markers.Count > 0)
                    screens[screen.Name] = new ScreenDefinition { Name = screen.Name, Markers = markers };
            }
        }
        foreach (ScreenDefinition screen in vision.Screens)
            screens[screen.Name] = screen;
        return screens;
    }

    private sealed class CallFrame(CompiledGraph graph, VariableScope scope, string? callerNodeId)
    {
        public CompiledGraph Graph { get; } = graph;

        public VariableScope Scope { get; } = scope;

        /// <summary>Node of the parent frame that called this module; null for the project graph.</summary>
        public string? CallerNodeId { get; } = callerNodeId;

        public Dictionary<string, object?> NodeState { get; } = new(StringComparer.Ordinal);
    }

    private enum TransitionKind
    {
        Goto,
        Follow,
        End,
    }

    private readonly record struct Transition(TransitionKind Kind, string? NodeId, string? Value, SessionState State, string? Message)
    {
        public static Transition Goto(string nodeId) => new(TransitionKind.Goto, nodeId, null, default, null);

        public static Transition Follow(string fromNodeId, string branch) => new(TransitionKind.Follow, fromNodeId, branch, default, null);

        public static Transition End(SessionState state, string? value, string? message) => new(TransitionKind.End, null, value, state, message);
    }

    private sealed class PendingOutcome(StuckContext context, StuckResolution resolution, string nodeKey)
    {
        public StuckContext Context { get; } = context;

        public StuckResolution Resolution { get; } = resolution;

        /// <summary>Node key of the stuck.</summary>
        public string NodeKey { get; } = nodeKey;

        /// <summary>Node key the resolution led to; null until applied (or for an exit).</summary>
        public string? TargetKey { get; set; }

        /// <summary>
        /// Stuck of an endless loop or no progress (<see cref="StuckReason.RepeatedState"/>, <see cref="StuckReason.NoProgress"/>):
        /// reaching the target node is no evidence, the escape needs real progress, a new screen or enough steps.
        /// </summary>
        public bool NeedsConfirmation { get; init; }

        /// <summary>Screen signature at the stuck; null when none was captured.</summary>
        public ulong? StuckScreen { get; init; }

        /// <summary>Steps run since the resolution was applied (only counted when <see cref="NeedsConfirmation"/>).</summary>
        public int StepsSinceApplied { get; set; }

        /// <summary>Settled outcome waiting to be reported; null while still open.</summary>
        public StuckOutcome? Outcome { get; set; }
    }

    private sealed class DeviceLostException() : Exception("The device disconnected.");

    private sealed class StepTimeoutException(string message) : Exception(message);
}
