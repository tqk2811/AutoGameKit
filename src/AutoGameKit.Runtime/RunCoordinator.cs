using AutoGameKit.Device;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Executors;
using AutoGameKit.Runtime.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime;

/// <summary>
/// Runs the SAME compiled project on many devices of the same game at once (Plan section 8): one
/// <see cref="RunSession"/> per device, in parallel through <see cref="DeviceManager.RunOnEachAsync"/>.
/// A failing device does not stop the others. Sessions can be paused/stopped one by one or all together.
/// <para>
/// Session events are forwarded (with the session in the args) so the Editor subscribes once; a failing
/// subscriber is logged and never stops the other subscribers nor the run.
/// Neither the device manager nor the devices are owned.
/// </para>
/// </summary>
public sealed class RunCoordinator
{
    private readonly DeviceManager _devices;
    private readonly ExecutorRegistry _executors;
    private readonly Dictionary<string, RunSession> _sessions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private readonly Lock _sync = new();
    private readonly ILogger _logger;

    public RunCoordinator(DeviceManager devices, ExecutorRegistry executors, RuntimeServices? services = null, RunOptions? options = null)
    {
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _executors = executors ?? throw new ArgumentNullException(nameof(executors));
        Services = services ?? new RuntimeServices();
        Options = options ?? RunOptions.Default;
        _logger = Services.LoggerFactory.CreateLogger("AutoGameKit.Runtime.RunCoordinator");
    }

    public RuntimeServices Services { get; }

    public RunOptions Options { get; }

    /// <summary>The latest session of every device that ran or runs (one per device key).</summary>
    public IReadOnlyList<RunSession> Sessions
    {
        get
        {
            lock (_sync)
                return _sessions.Values.ToList();
        }
    }

    public event EventHandler<SessionEventArgs>? SessionCreated;

    public event EventHandler<StepEventArgs>? StepStarted;

    public event EventHandler<StepEventArgs>? StepCompleted;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    public event EventHandler<StuckEventArgs>? StuckHandled;

    public RunSession? GetSession(string deviceKey)
    {
        lock (_sync)
            return _sessions.GetValueOrDefault(deviceKey);
    }

    /// <summary>
    /// Validates <paramref name="snapshot"/> with <paramref name="registry"/>, refuses it when it has blocking
    /// issues (<see cref="RunRejectedException"/>), compiles it and runs it on every device.
    /// <paramref name="projectDirectory"/> is the project folder on disk (<see cref="CompiledProject.ProjectDirectory"/>), null when unknown.
    /// </summary>
    public Task<IReadOnlyList<RunResult>> RunAsync(ProjectSnapshot snapshot, CommandRegistry registry, IEnumerable<IDevice> devices,
        int? maxParallel = null, CancellationToken cancellationToken = default, string? projectDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(registry);
        // Validate again with the registry that will compile it (the report may come from another registry).
        snapshot = snapshot with { Report = new Graph.Validation.GraphValidator(registry).Validate(snapshot.Project) };
        if (snapshot.Report.HasBlocking)
            throw new RunRejectedException(snapshot.Report);
        return RunAsync(CompiledProject.Compile(snapshot, registry, projectDirectory), devices, maxParallel, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="project"/> on every device in parallel (at most <paramref name="maxParallel"/> at once)
    /// and returns one result per device, in the order given. Throws before any device moves when a node has
    /// no executor, or a device already has a running session here.
    /// </summary>
    public async Task<IReadOnlyList<RunResult>> RunAsync(CompiledProject project, IEnumerable<IDevice> devices,
        int? maxParallel = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(devices);
        _executors.EnsureCovers(project);
        List<IDevice> list = devices.DistinctBy(x => x.Info.Key).ToList();
        List<RunSession> created = [];
        lock (_sync)
        {
            foreach (IDevice device in list)
            {
                if (_active.Contains(device.Info.Key))
                    throw new InvalidOperationException($"{device.Info.Key} already has a running session.");
            }
            // Build every session before registering any: a constructor failing leaves no device marked active.
            foreach (IDevice device in list)
                created.Add(new RunSession(project, device, _executors, Services, Options));
            foreach (RunSession session in created)
            {
                Attach(session);
                _sessions[session.DeviceKey] = session;
                _active.Add(session.DeviceKey);
            }
        }
        Dictionary<string, RunSession> byKey = created.ToDictionary(x => x.DeviceKey, StringComparer.Ordinal);
        IReadOnlyList<DeviceRunResult> runs;
        try
        {
            // Inside the try: whatever happens from here on, the devices are released below.
            foreach (RunSession session in created)
                Raise(SessionCreated, new SessionEventArgs(session));
            runs = await _devices.RunOnEachAsync(list, (device, token) => byKey[device.Info.Key].RunAsync(token), maxParallel, cancellationToken);
        }
        finally
        {
            lock (_sync)
                _active.ExceptWith(byKey.Keys);
        }

        List<RunResult> results = [];
        foreach (DeviceRunResult run in runs)
        {
            RunSession session = byKey[run.Device.Info.Key];
            // RunAsync never throws for run failures; an error here means it never started (cancelled while queued).
            results.Add(session.Result ?? new RunResult
            {
                DeviceKey = session.DeviceKey,
                State = run.Error is OperationCanceledException ? SessionState.Stopped : SessionState.Faulted,
                Message = run.Error?.Message,
                Error = run.Error,
            });
        }
        return results;
    }

    public void Pause(string deviceKey) => GetSession(deviceKey)?.Pause();

    public void Resume(string deviceKey) => GetSession(deviceKey)?.Resume();

    public void Stop(string deviceKey) => GetSession(deviceKey)?.Stop();

    public void PauseAll() => ForEach(x => x.Pause());

    public void ResumeAll() => ForEach(x => x.Resume());

    public void StopAll() => ForEach(x => x.Stop());

    private void ForEach(Action<RunSession> action)
    {
        foreach (RunSession session in Sessions)
            action(session);
    }

    private void Attach(RunSession session)
    {
        session.StepStarted += (_, e) => Raise(StepStarted, e);
        session.StepCompleted += (_, e) => Raise(StepCompleted, e);
        session.StateChanged += (_, e) => Raise(StateChanged, e);
        session.StuckHandled += (_, e) => Raise(StuckHandled, e);
    }

    // Each subscriber on its own: one throwing (Editor, logger) must not skip the others or break the run.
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
                _logger.LogError(ex, "A run coordinator event handler failed.");
            }
        }
    }
}
