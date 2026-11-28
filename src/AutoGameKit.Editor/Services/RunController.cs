using AutoGameKit.Device;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Editor.Agents;
using AutoGameKit.Editor.Services.Models;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime;
using AutoGameKit.Runtime.Agent;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Ocr;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Editor.Services;

/// <summary>
/// Test runs from the Editor and the MCP server: one run at a time, on one device, from the current snapshot.
/// Owns the <see cref="DeviceManager"/> (and the devices it opened). Events are raised on run threads.
/// </summary>
public sealed class RunController : IAsyncDisposable
{
    public const int MaxLogEntries = 2000;

    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(10);

    private readonly EditorSession _session;
    private readonly Func<EditorSettings> _settings;
    private readonly DeviceManager _devices;
    private readonly AgentHandlerFactory _agents;
    private readonly ILoggerFactory _loggerFactory;
    private readonly Lock _sync = new();
    private readonly LinkedList<LogEntry> _log = new();
    private CancellationTokenSource? _cts;
    private RunCoordinator? _coordinator;
    private Task? _run;
    private string? _selectedDeviceKey;
    private GraphDocument? _runDocument;
    private RunSession? _lastSession;
    private bool _disposed;

    /// <summary>Test hook: runs in <see cref="StartAsync"/> between reading the document and taking the lock.</summary>
    internal Action? BeforeStartLock { get; set; }

    /// <param name="providers">Device providers (Android, Windows); the manager built on them is owned.</param>
    public RunController(EditorSession session, Func<EditorSettings> settings, IEnumerable<IDeviceProvider> providers,
        ILoggerFactory? loggerFactory = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _devices = new DeviceManager(providers);
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _agents = new AgentHandlerFactory(_loggerFactory);
        _session.DocumentReplaced += OnDocumentReplaced;
    }

    public event EventHandler<StepEventArgs>? StepStarted;

    public event EventHandler<StepEventArgs>? StepCompleted;

    /// <summary>Raised when a run starts or ends (see <see cref="IsRunning"/>).</summary>
    public event EventHandler? RunningChanged;

    public event EventHandler<LogEntry>? Logged;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
                return _run is { IsCompleted: false };
        }
    }

    /// <summary>The last <see cref="MaxLogEntries"/> lines, oldest first.</summary>
    public IReadOnlyList<LogEntry> Log
    {
        get
        {
            lock (_log)
                return _log.ToList();
        }
    }

    /// <summary>Key of the device selected in the Editor (any thread); MCP may run on it (see <c>McpRunPolicy</c>).</summary>
    public string? SelectedDeviceKey
    {
        get => Volatile.Read(ref _selectedDeviceKey);
        set => Volatile.Write(ref _selectedDeviceKey, value);
    }

    /// <summary>Session of the current or last run (history, variables).</summary>
    public RunSession? LastSession
    {
        get => Volatile.Read(ref _lastSession);
        private set => Volatile.Write(ref _lastSession, value);
    }

    public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default)
        => _devices.ListAsync(cancellationToken);

    /// <summary>
    /// Starts a run on <paramref name="device"/>; returns once it started (the run goes on in the background).
    /// <paramref name="module"/> set = run only that module (through a temporary project graph calling it).
    /// <paramref name="denyReason"/> is asked again under the lock that decides the start (a check made earlier could
    /// be outdated by then): non-null = the start is refused with that reason.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="InvalidOperationException">A run is in progress, the project changed meanwhile, or <paramref name="denyReason"/> refused.</exception>
    public async Task StartAsync(DeviceInfo device, string? module = null, CancellationToken cancellationToken = default,
        Func<string?>? denyReason = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        GraphDocument document = _session.RequireDocument();
        ProjectSnapshot snapshot = document.Current;
        if (module is not null)
        {
            if (!snapshot.Project.Modules.ContainsKey(module))
                throw new KeyNotFoundException($"Module '{module}' does not exist.");
            snapshot = snapshot with { Project = WithModuleAsEntry(snapshot.Project, module) };
        }
        string? directory = document.Folder?.RootPath;
        BeforeStartLock?.Invoke();

        CancellationTokenSource cts;
        // Stands for the run while it starts (a second start is refused, WaitAsync waits on it); completed when the
        // start fails or, once started, when the real run ends.
        TaskCompletionSource starting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_run is { IsCompleted: false })
                throw new InvalidOperationException("A run is already in progress.");
            if (denyReason?.Invoke() is { } denied)
                throw new InvalidOperationException(denied);
            // The project may have been closed or replaced since RequireDocument: never run on a document that is gone.
            if (!ReferenceEquals(document, _session.Document))
                throw new InvalidOperationException("The project changed while the run was starting.");
            cts = _cts = new CancellationTokenSource();
            _run = starting.Task;
            _runDocument = document;
        }

        TemplateStore? templates = null;
        AgentResources? agent = null;
        // Stop() / DisposeAsync() cancel the start too (opening the device, starting the AI handler).
        using CancellationTokenSource startToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cts.Token);
        try
        {
            AddLog("info", $"Opening {device}...");
            IDevice opened = await _devices.OpenAsync(device, startToken.Token).ConfigureAwait(false);
            RuntimeServices services = new() { LoggerFactory = _loggerFactory };
            if (directory is not null)
            {
                templates = new TemplateStore(directory);
                TemplateMatcher matcher = new(templates);
                services = services with
                {
                    Vision = new VisionServices
                    {
                        Matcher = matcher,
                        ScreenRecognizer = new ScreenRecognizer(matcher),
                        PixelColor = new PixelColorMatcher(),
                        Ocr = new WindowsOcrEngine(),
                    },
                };
            }
            agent = await _agents.CreateAsync(_settings(), directory, startToken.Token).ConfigureAwait(false);
            if (agent is not null)
            {
                services = services.WithAgentStuckHandler(agent.Handler);
                AddLog("info", agent.Description);
            }

            RunCoordinator coordinator = new(_devices, _session.Catalog.Executors, services);
            coordinator.SessionCreated += (_, e) => LastSession = e.Session;
            coordinator.StepStarted += (_, e) =>
            {
                // Steps of a run whose project was closed or replaced must not highlight the new project.
                if (IsRunOfOpenDocument)
                    StepStarted?.Invoke(this, e);
            };
            coordinator.StepCompleted += OnStepCompleted;
            coordinator.StateChanged += (_, e) => AddLog("info", $"{e.Session.DeviceKey}: {e.Previous} -> {e.Current}");
            coordinator.StuckHandled += (_, e) => AddLog("warn",
                $"{e.Session.DeviceKey}: stuck at {e.Context.Module ?? "<project>"}/{e.Context.NodeId}: {e.Resolution.Kind}");

            TemplateStore? ownedTemplates = templates;
            AgentResources? ownedAgent = agent;
            templates = null;
            agent = null;
            lock (_sync)
            {
                _coordinator = coordinator;
                _run = Task.Run(() => RunAsync(coordinator, snapshot, opened, directory, cts.Token, ownedTemplates, ownedAgent),
                    CancellationToken.None);
                // After the run task completed, so IsRunning is already false for the listeners.
                _run.ContinueWith(_ => RunningChanged?.Invoke(this, EventArgs.Empty), TaskScheduler.Default);
                _run.ContinueWith(_ => starting.TrySetResult(), TaskScheduler.Default);
            }
            AddLog("info", module is null ? "Run started." : $"Run of module '{module}' started.");
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            templates?.Dispose();
            if (agent is not null)
                await agent.DisposeAsync().ConfigureAwait(false);
            lock (_sync)
            {
                _run = null;
                _coordinator = null;
                _cts = null;
            }
            cts.Dispose();
            starting.TrySetResult();
            AddLog("error", ex is OperationCanceledException ? "Start cancelled." : $"Cannot start: {ex.Message}");
            throw;
        }
    }

    /// <summary>Asks the run (or the start in progress) to stop; returns at once.</summary>
    public void Stop()
    {
        lock (_sync)
        {
            if (_cts is null)
                return;
            AddLog("info", "Stop requested.");
            _coordinator?.StopAll();
            _cts.Cancel();
        }
    }

    /// <summary>Waits for the current run (if any) to end.</summary>
    public Task WaitAsync()
    {
        lock (_sync)
            return _run ?? Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        lock (_sync)
            _disposed = true;
        _session.DocumentReplaced -= OnDocumentReplaced;
        Stop();
        Task run = WaitAsync();
        // Devices are only released once the run (or the start) really ended: never under a running command.
        if (await Task.WhenAny(run, Task.Delay(DisposeTimeout)).ConfigureAwait(false) != run)
        {
            AddLog("warn", $"The run did not stop within {DisposeTimeout.TotalSeconds:0} s; its device is left open.");
            return;
        }
        await _devices.DisposeAsync().ConfigureAwait(false);
    }

    internal void AddLog(string level, string message)
    {
        LogEntry entry = new(DateTimeOffset.Now, level, message);
        lock (_log)
        {
            _log.AddLast(entry);
            while (_log.Count > MaxLogEntries)
                _log.RemoveFirst();
        }
        Logged?.Invoke(this, entry);
    }

    /// <summary>Project whose graph only calls <paramref name="module"/>: entry, then a module call.</summary>
    internal static ProjectModel WithModuleAsEntry(ProjectModel project, string module)
    {
        GraphNode call = new() { Id = "call", Type = CallModuleCommand.Id };
        call = call with { Parameters = call.Parameters.Add(CallModuleCommand.ModuleParameter, JsonValues.From(module)) };
        GraphModel graph = new()
        {
            Nodes = [new GraphNode { Id = "start", Type = EntryCommand.Id }, call],
            Edges = [new GraphEdge { From = "start", Branch = BranchIds.Next, To = "call" }],
        };
        return project with { Graph = graph };
    }

    private bool IsRunOfOpenDocument
    {
        get
        {
            lock (_sync)
                return ReferenceEquals(_runDocument, _session.Document);
        }
    }

    /// <summary>The project of the run was closed or replaced: the run is stopped (its graph is gone from the Editor).</summary>
    private void OnDocumentReplaced(object? sender, EventArgs e)
    {
        bool stale;
        lock (_sync)
            stale = _cts is not null && !ReferenceEquals(_runDocument, _session.Document);
        if (!stale)
            return;
        AddLog("warn", "The project was closed or replaced: stopping the run.");
        Stop();
    }

    private void OnStepCompleted(object? sender, StepEventArgs e)
    {
        if (!IsRunOfOpenDocument)
            return;
        if (e.Record is StepRecord record)
        {
            string level = record.Error is not null ? "error" : record.Stuck is not null ? "warn" : "step";
            AddLog(level, record + (record.Stuck is null ? "" : $" stuck: {record.Stuck}"));
        }
        StepCompleted?.Invoke(this, e);
    }

    private async Task RunAsync(RunCoordinator coordinator, ProjectSnapshot snapshot, IDevice device, string? directory,
        CancellationToken token, TemplateStore? templates, AgentResources? agent)
    {
        try
        {
            IReadOnlyList<RunResult> results = await coordinator.RunAsync(snapshot, _session.Registry, [device], 1, token, directory).ConfigureAwait(false);
            foreach (RunResult result in results)
            {
                AddLog(result.State == SessionState.Completed ? "info" : "warn",
                    $"{result.DeviceKey}: {result.State} result={result.Result ?? "-"} steps={result.Steps} {result.Message}");
            }
        }
        catch (RunRejectedException ex)
        {
            AddLog("error", "Run rejected, the graph has blocking issues:");
            foreach (GraphIssue issue in ex.Report.Issues.Where(x => x.IsBlocking))
                AddLog("error", "  " + issue);
        }
        catch (Exception ex)
        {
            AddLog("error", $"Run failed: {ex.Message}");
        }
        finally
        {
            templates?.Dispose();
            if (agent is not null)
            {
                try
                {
                    await agent.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    AddLog("warn", $"Releasing the AI handler failed: {ex.Message}");
                }
            }
            lock (_sync)
            {
                _coordinator = null;
                _cts?.Dispose();
                _cts = null;
            }
            AddLog("info", "Run ended.");
        }
    }
}
