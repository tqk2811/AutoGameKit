using System.Collections.Concurrent;
using AutoGameKit.Device;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

public class RunCoordinatorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static RunCoordinator CreateCoordinator(RuntimeServices? services = null)
        => new(new DeviceManager([]), Catalog.Executors, services);

    private static ProjectModel Counting(string name, int devices) => WithMain(Flow(
        [
            Node("in", "flow.entry"),
            Node("meet", "test.rendezvous", ("count", devices)),
            Node("inc", "data.increment", ("variable", "n")),
            Node("ok", "flow.return", ("result", "success")),
        ],
        Edge("in", "next", "meet"), Edge("meet", "next", "inc"), Edge("inc", "next", "ok"))) with
    {
        Name = name,
        Variables = [new VariableDefinition { Name = "n", Type = VariableType.Integer, Default = JsonValues.From(0) }],
    };

    private static ProjectModel Blocking() => WithMain(Flow(
        [Node("in", "flow.entry"), Node("x", "test.block")], Edge("in", "next", "x")));

    [Fact]
    public async Task SameProject_RunsInParallelOnEveryDevice_WithItsOwnVariables()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice[] devices = [new("a"), new("b"), new("c")];
        ConcurrentBag<string> created = [];
        ConcurrentBag<string> steps = [];
        coordinator.SessionCreated += (_, e) => created.Add(e.Session.DeviceKey);
        coordinator.StepStarted += (_, e) => steps.Add($"{e.Session.DeviceKey}:{e.NodeId}");

        IReadOnlyList<RunResult> results = await coordinator.RunAsync(Compile(Counting(nameof(SameProject_RunsInParallelOnEveryDevice_WithItsOwnVariables), 3)),
            devices, cancellationToken: Token);

        Assert.All(results, x => Assert.Equal(SessionState.Completed, x.State));
        Assert.Equal(devices.Select(x => x.Info.Key), results.Select(x => x.DeviceKey));
        Assert.All(coordinator.Sessions, x => Assert.Equal(1L, x.Variables.Get("n")));
        Assert.Equal(3, created.Count);
        Assert.Equal(3, steps.Count(x => x.EndsWith(":meet", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ADeadDevice_DoesNotStopTheOthers()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice dead = new("dead");
        dead.Kill();
        FakeDevice[] devices = [new("a"), dead, new("b")];

        IReadOnlyList<RunResult> results = await coordinator.RunAsync(Compile(Counting(nameof(ADeadDevice_DoesNotStopTheOthers), 2)), devices,
            cancellationToken: Token);

        Assert.Equal([SessionState.Completed, SessionState.DeviceLost, SessionState.Completed], results.Select(x => x.State));
    }

    [Fact]
    public async Task StopOne_ThenStopAll()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice[] devices = [new("a"), new("b")];
        TaskCompletionSource bothBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int blocked = 0;
        coordinator.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x" && Interlocked.Increment(ref blocked) == 2)
                bothBlocked.TrySetResult();
        };

        Task<IReadOnlyList<RunResult>> run = coordinator.RunAsync(Compile(Blocking()), devices, cancellationToken: Token);
        await bothBlocked.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        coordinator.Stop(devices[0].Info.Key);
        RunResult first = await WaitForResultAsync(coordinator.GetSession(devices[0].Info.Key)!);
        Assert.Equal(SessionState.Stopped, first.State);
        Assert.Equal(SessionState.Running, coordinator.GetSession(devices[1].Info.Key)!.State);
        coordinator.StopAll();
        IReadOnlyList<RunResult> results = await run.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.All(results, x => Assert.Equal(SessionState.Stopped, x.State));
    }

    [Fact]
    public async Task PauseAll_ThenResumeAll()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice[] devices = [new("a"), new("b")];
        ProjectModel project = Counting(nameof(PauseAll_ThenResumeAll), 2);
        ConcurrentBag<string> paused = [];
        TaskCompletionSource allPaused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StateChanged += (_, e) =>
        {
            if (e.Current == SessionState.Paused)
            {
                paused.Add(e.Session.DeviceKey);
                if (paused.Count == 2)
                    allPaused.TrySetResult();
            }
        };
        coordinator.SessionCreated += (_, e) => e.Session.Pause();

        Task<IReadOnlyList<RunResult>> run = coordinator.RunAsync(Compile(project), devices, cancellationToken: Token);
        await allPaused.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.False(run.IsCompleted);
        coordinator.ResumeAll();
        IReadOnlyList<RunResult> results = await run.WaitAsync(TimeSpan.FromSeconds(20), Token);

        Assert.All(results, x => Assert.Equal(SessionState.Completed, x.State));
    }

    [Fact]
    public async Task MaxParallel_RunsTheDevicesOneAtATime()
    {
        // Each session blocks at x until stopped; it is stopped only once it is the single one running, and the next
        // one may start only after that. No sleep: the order is driven by the events themselves.
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice[] devices = [new("a"), new("b"), new("c")];
        int running = 0;
        int maxRunning = 0;
        coordinator.StateChanged += (_, e) =>
        {
            if (e.Previous == SessionState.Pending && e.Current == SessionState.Running)
            {
                int now = Interlocked.Increment(ref running);
                InterlockedMax(ref maxRunning, now);
            }
            else if (e.Current is SessionState.Stopped or SessionState.Completed or SessionState.Faulted or SessionState.Stuck or SessionState.DeviceLost)
            {
                Interlocked.Decrement(ref running);
            }
        };
        coordinator.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                e.Session.Stop();
        };

        IReadOnlyList<RunResult> results = await coordinator.RunAsync(Compile(Blocking()), devices, maxParallel: 1, cancellationToken: Token)
            .WaitAsync(TimeSpan.FromSeconds(20), Token);

        Assert.All(results, x => Assert.Equal(SessionState.Stopped, x.State));
        Assert.Equal(1, Volatile.Read(ref maxRunning));
    }

    [Fact]
    public async Task StopAll_StopsTheQueuedDevicesToo()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice[] devices = [new("a"), new("b"), new("c")];
        TaskCompletionSource oneBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                oneBlocked.TrySetResult();
        };

        Task<IReadOnlyList<RunResult>> run = coordinator.RunAsync(Compile(Blocking()), devices, maxParallel: 1, cancellationToken: Token);
        await oneBlocked.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        coordinator.StopAll();
        IReadOnlyList<RunResult> results = await run.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.All(results, x => Assert.Equal(SessionState.Stopped, x.State));
    }

    [Fact]
    public async Task AThrowingSessionCreatedHandler_NeitherBreaksTheRun_NorKeepsTheDeviceBusy()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice device = new();
        List<string> seen = [];
        coordinator.SessionCreated += (_, _) => throw new InvalidOperationException("listener bug");
        coordinator.SessionCreated += (_, e) => seen.Add(e.Session.DeviceKey);
        ProjectModel project = Counting(nameof(AThrowingSessionCreatedHandler_NeitherBreaksTheRun_NorKeepsTheDeviceBusy), 1);

        IReadOnlyList<RunResult> first = await coordinator.RunAsync(Compile(project), [device], cancellationToken: Token);
        IReadOnlyList<RunResult> again = await coordinator.RunAsync(Compile(project with { Name = project.Name + "2" }), [device], cancellationToken: Token);

        Assert.Equal(SessionState.Completed, Assert.Single(first).State);
        Assert.Equal(SessionState.Completed, Assert.Single(again).State);
        Assert.Equal([device.Info.Key, device.Info.Key], seen);
    }

    [Fact]
    public async Task AThrowingForwardedEventHandler_DoesNotSkipTheOtherSubscribers()
    {
        RunCoordinator coordinator = CreateCoordinator();
        ConcurrentQueue<string> steps = [];
        coordinator.StepStarted += (_, _) => throw new InvalidOperationException("listener bug");
        coordinator.StepStarted += (_, e) => steps.Enqueue(e.NodeId);

        IReadOnlyList<RunResult> results = await coordinator.RunAsync(Compile(Counting(nameof(AThrowingForwardedEventHandler_DoesNotSkipTheOtherSubscribers), 1)),
            [new FakeDevice()], cancellationToken: Token);

        Assert.Equal(SessionState.Completed, Assert.Single(results).State);
        Assert.Equal(["start", "call", "in", "meet", "inc", "ok", "end"], steps);
    }

    [Fact]
    public async Task BlockingIssues_AreRefusedBeforeAnyDeviceMoves()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice device = new();
        ProjectModel project = WithMain(Flow([Node("in", "flow.entry"), Node("x", "plugin.unknown")], Edge("in", "next", "x")));

        RunRejectedException error = await Assert.ThrowsAsync<RunRejectedException>(
            () => coordinator.RunAsync(Snapshot(project), Catalog.Commands, [device], cancellationToken: Token));

        Assert.True(error.Report.HasBlocking);
        Assert.Empty(coordinator.Sessions);
        Assert.Empty(device.Actions);
    }

    [Fact]
    public async Task ASnapshotWithoutBlockingIssues_Runs()
    {
        RunCoordinator coordinator = CreateCoordinator();

        IReadOnlyList<RunResult> results = await coordinator.RunAsync(Snapshot(Counting(nameof(ASnapshotWithoutBlockingIssues_Runs), 1)), Catalog.Commands,
            [new FakeDevice()], cancellationToken: Token);

        Assert.Equal(SessionState.Completed, Assert.Single(results).State);
    }

    [Fact]
    public async Task TheSameDevice_CannotRunTwiceAtOnce()
    {
        RunCoordinator coordinator = CreateCoordinator();
        FakeDevice device = new();
        TaskCompletionSource blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                blocked.TrySetResult();
        };

        Task<IReadOnlyList<RunResult>> run = coordinator.RunAsync(Compile(Blocking()), [device], cancellationToken: Token);
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RunAsync(Compile(Blocking()), [device], cancellationToken: Token));
        coordinator.StopAll();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Token);

        IReadOnlyList<RunResult> again = await coordinator.RunAsync(Compile(Counting(nameof(TheSameDevice_CannotRunTwiceAtOnce), 1)), [device],
            cancellationToken: Token);
        Assert.Equal(SessionState.Completed, Assert.Single(again).State);
    }

    [Fact]
    public void AiQuota_IsPerDevice_AndSlidesOverAnHour()
    {
        ManualTime time = new();
        AiCallLimiter limiter = new(callsPerHour: 2, time);
        Interfaces.IAiCallBudget a = limiter.GetBudget("a");

        Assert.True(a.TryAcquire(out _));
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.True(a.TryAcquire(out _));
        Assert.False(a.TryAcquire(out _));
        Assert.True(limiter.GetBudget("b").TryAcquire(out _));
        time.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(1, a.Remaining);
        Assert.True(a.TryAcquire(out _));
        Assert.Same(a, limiter.GetBudget("a"));
    }

    private static async Task<RunResult> WaitForResultAsync(RunSession session)
    {
        for (int i = 0; i < 1000 && session.Result is null; i++)
            await Task.Delay(10, Token);
        return session.Result ?? throw new TimeoutException();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current = Volatile.Read(ref target);
        while (value > current)
        {
            int seen = Interlocked.CompareExchange(ref target, value, current);
            if (seen == current)
                return;
            current = seen;
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
