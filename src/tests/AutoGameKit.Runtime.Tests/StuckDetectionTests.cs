using System.Drawing;
using System.Text.Json;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Stuck;
using AutoGameKit.Runtime.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

/// <summary>Stuck detection (node cycles, no progress, waits) and stuck handling limits of <see cref="RunSession"/>.</summary>
public class StuckDetectionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static RunSession CreateSession(ProjectModel project, FakeDevice? device = null, RuntimeServices? services = null, RunOptions? options = null)
        => new(Compile(project), device ?? new FakeDevice(), Catalog.Executors, services, options);

    // Main: in -> x, where x always returns an unconnected "timeout" (stuck).
    private static ProjectModel StuckAtX(params GraphNode[] extra)
        => WithMain(Flow([Node("in", "flow.entry"), Node("x", "test.branch", ("branch", "timeout")), .. extra], Edge("in", "next", "x")));

    [Fact]
    public async Task StuckAttempts_AreNotReset_ByAnotherNodeRunningInBetween()
    {
        // x stuck -> handler jumps to y -> y runs -> back to x, stuck again. Before the fix, y running reset the
        // attempt count so the handler was asked forever (here: until it gave up itself and stopped).
        ProjectModel project = StuckAtX(Node("y", "test.branch"));
        project = project with
        {
            Modules = ProjectModel.CreateModules([project.Modules["Main"] with { Graph = project.Modules["Main"].Graph with { Edges = project.Modules["Main"].Graph.Edges.Add(Edge("y", "next", "x")) } }]),
        };
        int calls = 0;
        RecordingStuckHandler handler = new(_ => ++calls > 10 ? StuckResolution.Stop("handler looped") : StuckResolution.JumpTo(null, "y"));
        RunSession session = CreateSession(project, services: new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Equal([0, 1, 2], handler.Contexts.Select(x => x.Attempt));
    }

    [Fact]
    public async Task StuckHandlerCalls_AreCappedPerWindow_ThenTheSessionEndsStuck()
    {
        // Each round: x stuck -> handler jumps to a return (real progress: attempts reset) -> the root calls Main again.
        GraphModel main = Flow(
            [Node("in", "flow.entry"), Node("x", "test.branch", ("branch", "timeout")), Node("ret", "flow.return", ("result", "success"))],
            Edge("in", "next", "x"));
        GraphModel root = Flow(
            [Node("start", "flow.entry"), Node("call", "flow.callModule", ("module", "Main")), Node("end", "flow.return", ("result", "done"))],
            Edge("start", "next", "call"), Edge("call", "success", "call"), Edge("call", "failure", "end"));
        int calls = 0;
        RecordingStuckHandler handler = new(x => x.Attempt > 0 || ++calls > 10 ? StuckResolution.Stop("not capped") : StuckResolution.JumpTo(null, "ret"));
        RunSession session = CreateSession(Project(root, Module("Main", main)), services: new RuntimeServices { StuckHandler = handler },
            options: new RunOptions { MaxStuckHandlerCalls = 5 });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Equal(5, handler.Contexts.Count);
        Assert.Contains("already called 5 times", result.Message);
    }

    [Fact]
    public async Task StuckHandlerCalls_WindowSlides()
    {
        FakeTimeProvider time = new();
        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("x", "test.branch", ("branch", "timeout")),
                Node("wait", "test.advanceTime", ("ms", 31 * 60 * 1000)),
                Node("ret", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "x"), Edge("wait", "next", "ret"));
        GraphModel root = Flow(
            [Node("start", "flow.entry"), Node("call", "flow.callModule", ("module", "Main")), Node("end", "flow.return", ("result", "done"))],
            Edge("start", "next", "call"), Edge("call", "success", "call"), Edge("call", "failure", "end"));
        // Two calls per 31 minutes against a cap of 2 per hour: never more than 2 in any hour, so only Stop ends it.
        int calls = 0;
        RecordingStuckHandler handler = new(_ => ++calls >= 6 ? StuckResolution.Stop("enough") : StuckResolution.JumpTo(null, "wait"));
        RunSession session = CreateSession(Project(root, Module("Main", main)), services: new RuntimeServices { StuckHandler = handler, TimeProvider = time },
            options: new RunOptions { MaxStuckHandlerCalls = 2, StepTimeout = null, NoProgressTimeout = null, StuckHandlerTimeout = null });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
        Assert.Equal(6, handler.Contexts.Count);
    }

    [Fact]
    public async Task StuckHandler_ThatNeverAnswers_TimesOut_AsUnresolved()
    {
        HangingStuckHandler handler = new();
        RunSession session = CreateSession(StuckAtX(), services: new RuntimeServices { StuckHandler = handler },
            options: new RunOptions { StuckHandlerTimeout = TimeSpan.FromMilliseconds(100) });

        RunResult result = await session.RunAsync(Token).WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Contains(session.History.Snapshot(), x => x.Stuck is not null && x.Stuck.Contains("timed out"));
    }

    [Fact]
    public async Task Replay_FailingOnALiveDevice_IsUnresolved_NotAFault()
    {
        FakeDevice device = new() { FailTaps = true };
        RecordingStuckHandler handler = new(_ => StuckResolution.Retry([ReplayAction.Tap(0.5, 0.5)]));
        RunSession session = CreateSession(StuckAtX(), device, new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Single(handler.Contexts);
    }

    [Fact]
    public async Task Replay_OnADeviceThatDied_IsDeviceLost()
    {
        FakeDevice device = new();
        RecordingStuckHandler handler = new(_ =>
        {
            device.Kill();
            return StuckResolution.Retry([ReplayAction.Tap(0.5, 0.5)]);
        });
        RunSession session = CreateSession(StuckAtX(), device, new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.DeviceLost, result.State);
    }

    [Fact]
    public async Task Replay_MapsNormalizedPoints_AndClampsThem()
    {
        FakeDevice device = new(screenSize: new Size(200, 100));
        RecordingStuckHandler handler = new(x => x.Attempt == 0
            ? StuckResolution.Retry([ReplayAction.Tap(0.5, 0.25), ReplayAction.Swipe(-1, 0, 2, 1, TimeSpan.FromMilliseconds(10)), ReplayAction.LongPress(double.NaN, 1, TimeSpan.Zero)])
            : StuckResolution.Unresolved());
        RunSession session = CreateSession(StuckAtX(), device, new RuntimeServices { StuckHandler = handler });

        await session.RunAsync(Token);

        Assert.Equal(["tap 100,25", "swipe 0,0 199,99 10", "longpress 0,99 0"], device.Actions);
    }

    [Fact]
    public async Task JumpToModule_ReplacesTheStuckModule_AndReturnsToItsCaller()
    {
        ProjectModel project = StuckAtX();
        ModuleModel other = Module("Other", Flow([Node("in", "flow.entry"), Node("r", "flow.return", ("result", "success"))], Edge("in", "next", "r")), "success");
        project = project with { Modules = ProjectModel.CreateModules([project.Modules["Main"], other]) };
        project = project with
        {
            Graph = project.Graph with
            {
                Nodes = project.Graph.Nodes.Add(Node("won", "flow.return", ("result", "won"))),
                Edges = [.. project.Graph.Edges.Where(x => x.Branch != "success"), Edge("call", "success", "won")],
            },
        };
        RecordingStuckHandler handler = new(_ => StuckResolution.JumpTo("Other", null));
        RunSession session = CreateSession(project, services: new RuntimeServices { StuckHandler = handler });
        List<string> started = [];
        session.StepStarted += (_, e) => started.Add($"{e.Module ?? "-"}/{e.NodeId}");

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal("won", result.Result);
        Assert.Single(handler.Contexts);
        Assert.Equal(["-/start", "-/call", "Main/in", "Main/x", "Other/in", "Other/r", "-/won"], started);
    }

    [Fact]
    public async Task JumpToModule_FromTheProjectGraph_CallsTheModule_FromTheStuckNode()
    {
        // Stuck in the project graph: there is no module to replace, so the target is called from the stuck node
        // and its result comes back on that node's branches.
        GraphModel root = Flow(
            [Node("start", "flow.entry"), Node("x", "test.branch", ("branch", "timeout"), ("branches", "next,success")), Node("done", "flow.return", ("result", "fixed"))],
            Edge("start", "next", "x"), Edge("x", "success", "done"));
        ModuleModel other = Module("Other", Flow([Node("in", "flow.entry"), Node("r", "flow.return", ("result", "success"))], Edge("in", "next", "r")));
        RecordingStuckHandler handler = new(_ => StuckResolution.JumpTo("Other", null));
        RunSession session = CreateSession(Project(root, other), services: new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal("fixed", result.Result);
        Assert.Single(handler.Contexts);
    }

    [Fact]
    public async Task StuckHandler_AbandonedByTheTimeout_StillReadsAValidFrame()
    {
        LateStuckHandler handler = new();
        RunSession session = CreateSession(StuckAtX(), services: new RuntimeServices { StuckHandler = handler },
            options: new RunOptions { StuckHandlerTimeout = TimeSpan.FromMilliseconds(100) });

        RunResult result = await session.RunAsync(Token).WaitAsync(TimeSpan.FromSeconds(30), Token);
        handler.Release.SetResult();
        Size size = await handler.Read.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.True(size.Width > 0 && size.Height > 0);
    }

    [Fact]
    public async Task WaitLoop_OnAStaticScreen_IsNotARepeatedState()
    {
        // find -> control.wait -> find ... on a frozen screen: polling on purpose, not an endless loop.
        GraphModel loop = Flow(
            [
                Node("in", "flow.entry"),
                Node("find", "test.branch", ("capture", true)),
                Node("wait", "control.wait", ("durationMs", 1)),
                Node("count", "data.increment", ("variable", "n")),
                Node("more", "control.if", ("condition", "n < 10")),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "find"), Edge("find", "next", "wait"), Edge("wait", "next", "count"), Edge("count", "next", "more"),
            Edge("more", "true", "find"), Edge("more", "false", "ok"));
        ProjectModel project = WithMain(loop) with { Variables = [new VariableDefinition { Name = "n", Type = VariableType.Integer, Default = JsonSerializer.SerializeToElement(0) }] };

        RunResult result = await CreateSession(project, options: new RunOptions { MaxCycleRepeats = 3 }).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
    }

    [Fact]
    public async Task NoProgress_IsDetected_OnBusyTimeWithoutProgress()
    {
        FakeTimeProvider time = new();
        RecordingStuckHandler handler = new(_ => StuckResolution.Stop());
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("busy", "test.advanceTime", ("ms", 11 * 60 * 1000)), Node("ok", "flow.return", ("result", "success"))],
            Edge("in", "next", "busy"), Edge("busy", "next", "ok"))),
            services: new RuntimeServices { StuckHandler = handler, TimeProvider = time }, options: new RunOptions { StepTimeout = null });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
        Assert.Equal(StuckReason.NoProgress, Assert.Single(handler.Contexts).Reason);
    }

    [Fact]
    public async Task NoProgress_DoesNotCount_TheTimeOfADeliberateWait()
    {
        SignalingTimeProvider time = new();
        RecordingStuckHandler handler = new(_ => StuckResolution.Stop());
        RunSession session = CreateSession(WithMain(Flow(
            [
                Node("in", "flow.entry"),
                Node("wait", "control.wait", ("durationMs", 11 * 60 * 1000)),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "wait"), Edge("wait", "next", "ok"))),
            services: new RuntimeServices { StuckHandler = handler, TimeProvider = time }, options: new RunOptions { StepTimeout = null });

        Task<RunResult> run = session.RunAsync(Token);
        await time.TimerCreated.WaitAsync(TimeSpan.FromSeconds(10), Token);
        time.Fake.Advance(TimeSpan.FromMinutes(11));
        RunResult result = await run.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Empty(handler.Contexts);
    }

    [Fact]
    public async Task ProjectSetting_TurnsNoProgressOff_ForAModule()
    {
        FakeTimeProvider time = new();
        ProjectModel project = WithMain(Flow(
            [Node("in", "flow.entry"), Node("busy", "test.advanceTime", ("ms", 11 * 60 * 1000)), Node("ok", "flow.return", ("result", "success"))],
            Edge("in", "next", "busy"), Edge("busy", "next", "ok")));
        project = project with { Settings = project.Settings.Add("stuckDetection", JsonValues.Parse("""{"modules":{"Main":{"noProgressTimeoutMs":0}}}""")) };
        RunSession session = CreateSession(project, services: new RuntimeServices { TimeProvider = time }, options: new RunOptions { StepTimeout = null });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
    }

    [Fact]
    public async Task ProjectSetting_TurnsTheCycleDetectionOff_ForANode()
    {
        // look -> tap -> (count, if) -> look ... 10 times on a frozen screen: a cycle, but "look" allows it.
        GraphModel loop = Flow(
            [
                Node("in", "flow.entry"),
                Node("look", "test.branch", ("capture", true)),
                Node("tap", "action.tap", ("point", new { x = 1, y = 2 })),
                Node("count", "data.increment", ("variable", "n")),
                Node("more", "control.if", ("condition", "n < 10")),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "look"), Edge("look", "next", "tap"), Edge("tap", "next", "count"), Edge("count", "next", "more"),
            Edge("more", "true", "look"), Edge("more", "false", "ok"));
        ProjectModel project = WithMain(loop) with { Variables = [new VariableDefinition { Name = "n", Type = VariableType.Integer, Default = JsonSerializer.SerializeToElement(0) }] };
        RunOptions options = new() { MaxCycleRepeats = 3 };
        ProjectModel allowed = project with { Settings = project.Settings.Add("stuckDetection", JsonValues.Parse("""{"nodes":{"Main/look":{"maxCycleRepeats":0}}}""")) };

        RunResult blocked = await CreateSession(project, options: options).RunAsync(Token);
        RunResult passed = await CreateSession(allowed, options: options).RunAsync(Token);

        Assert.Equal(SessionState.Stuck, blocked.State);
        Assert.Equal(SessionState.Completed, passed.State);
    }

    [Fact]
    public async Task PureComputation_IsNotPartOfACycle()
    {
        // A data/if loop of 50 rounds: never a repeated state, even with a tiny cycle limit.
        GraphModel loop = Flow(
            [
                Node("in", "flow.entry"),
                Node("count", "data.increment", ("variable", "n")),
                Node("more", "control.if", ("condition", "n < 50")),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "count"), Edge("count", "next", "more"), Edge("more", "true", "count"), Edge("more", "false", "ok"));
        ProjectModel project = WithMain(loop) with { Variables = [new VariableDefinition { Name = "n", Type = VariableType.Integer, Default = JsonSerializer.SerializeToElement(0) }] };

        RunResult result = await CreateSession(project, options: new RunOptions { MaxCycleRepeats = 2 }).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
    }

    [Fact]
    public void Monitor_FindsCycles_AndScreenNoiseWithinTheHammingLimitIsTheSameScreen()
    {
        ProgressMonitor monitor = new(TimeProvider.System, maxCycleLength: 4, sameScreenMaxBits: 6);
        monitor.ObserveScreen(0);
        Assert.Equal((0, 0), monitor.Count("a"));
        Assert.Equal((0, 0), monitor.Count("b"));
        Assert.Equal((0, 0), monitor.Count("c"));
        Assert.Equal((0, 0), monitor.Count("a"));
        monitor.Count("b");
        Assert.Equal((2, 3), monitor.Count("c"));

        monitor.ObserveScreen(0b11_1111); // 6 bits off: noise
        monitor.Count("a");
        monitor.Count("b");
        Assert.Equal((3, 3), monitor.Count("c"));

        monitor.ObserveScreen(0b111_1111); // 7 bits off the cycle's screen: a new screen restarts the counting
        Assert.Equal((0, 0), monitor.Count("a"));
    }

    [Fact]
    public void Monitor_NewScreensRestartTheTimer_ButAPingPongDoesNot()
    {
        FakeTimeProvider time = new();
        ProgressMonitor monitor = new(time, maxCycleLength: 4, sameScreenMaxBits: 6);
        monitor.ObserveScreen(0);
        monitor.ObserveScreen(ulong.MaxValue);
        time.Advance(TimeSpan.FromMinutes(1));
        for (int i = 0; i < 10; i++)
            monitor.ObserveScreen(i % 2 == 0 ? 0UL : ulong.MaxValue);
        Assert.Equal(TimeSpan.FromMinutes(1), monitor.SinceProgress);

        monitor.ExcludeWait(TimeSpan.FromSeconds(40));
        Assert.Equal(TimeSpan.FromSeconds(20), monitor.SinceProgress);
        monitor.ObserveScreen(0xFFFF_0000);
        Assert.Equal(TimeSpan.Zero, monitor.SinceProgress);
    }

    private sealed class RecordingStuckHandler(Func<StuckContext, StuckResolution> decide) : IStuckHandler
    {
        public List<StuckContext> Contexts { get; } = [];

        public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
        {
            Contexts.Add(context);
            return Task.FromResult(decide(context));
        }
    }

    // Ignores its token: answers only after the session gave up on it, then reads the frame it was given.
    private sealed class LateStuckHandler : IStuckHandler
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<Size> Read { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
        {
            await Release.Task;
            try
            {
                Read.SetResult(context.Frame!.Image.Size);
            }
            catch (Exception ex)
            {
                Read.SetException(ex);
            }
            return StuckResolution.Unresolved();
        }
    }

    // Ignores its token and never answers.
    private sealed class HangingStuckHandler : IStuckHandler
    {
        public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
            => new TaskCompletionSource<StuckResolution>().Task;
    }
}
