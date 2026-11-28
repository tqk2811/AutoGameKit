using System.Drawing;
using System.Text.Json;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

public class RunSessionTests
{
    private static RunSession CreateSession(ProjectModel project, FakeDevice? device = null, RuntimeServices? services = null, RunOptions? options = null)
        => new(Compile(project), device ?? new FakeDevice(), Catalog.Executors, services, options);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_ControlAndDataCommands_LoopsAndReturnsTheModuleResult()
    {
        // total = 0; loop 3 times { total += 2 }; if total == 6 -> success else failure
        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("init", "data.set", ("variable", "total"), ("value", "0")),
                Node("loop", "control.loop", ("count", 3), ("counter", "i")),
                Node("add", "data.increment", ("variable", "total"), ("amount", 2)),
                Node("log", "data.log", ("message", "total=${total} i=${i}")),
                Node("check", "control.if", ("condition", "total == 6 and i == 2")),
                Node("ok", "flow.return", ("result", "success")),
                Node("ko", "flow.return", ("result", "failure")),
            ],
            Edge("in", "next", "init"),
            Edge("init", "next", "loop"),
            Edge("loop", "loop", "add"),
            Edge("add", "next", "log"),
            Edge("log", "next", "loop"),
            Edge("loop", "done", "check"),
            Edge("check", "true", "ok"),
            Edge("check", "false", "ko"));
        ProjectModel project = WithMain(main) with { Variables = [new VariableDefinition { Name = "total", Type = VariableType.Integer }] };
        project = project with { Graph = project.Graph with { Edges = [.. project.Graph.Edges.Where(x => x.Branch != "success"), Edge("call", "success", "win")], Nodes = project.Graph.Nodes.Add(Node("win", "flow.return", ("result", "won"))) } };
        RunSession session = CreateSession(project);

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal("won", result.Result);
        Assert.Equal(6L, session.Variables.Get("total"));
        Assert.Equal(SessionState.Completed, session.State);
        Assert.Null(session.Current);
    }

    [Fact]
    public async Task Run_RaisesStepEvents_InOrder_ForTheEditor()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("ok", "flow.return", ("result", "success"))],
            Edge("in", "next", "ok"))));
        List<string> started = [];
        List<string> completed = [];
        List<SessionState> states = [];
        session.StepStarted += (_, e) => started.Add($"{e.Module ?? "-"}/{e.NodeId}");
        session.StepCompleted += (_, e) => completed.Add($"{e.NodeId}:{e.Record!.Branch}");
        session.StateChanged += (_, e) => states.Add(e.Current);
        session.StepStarted += (_, _) => throw new InvalidOperationException("listener bug must not stop the run");

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(["-/start", "-/call", "Main/in", "Main/ok", "-/end"], started);
        Assert.Equal(["start:next", "call:next", "in:next", "ok:success", "end:done"], completed);
        Assert.Equal([SessionState.Running, SessionState.Completed], states);
        Assert.Equal(5, session.History.Snapshot().Count);
    }

    [Fact]
    public void Create_NodeWithoutExecutor_IsRefusedBeforeRunning()
    {
        ProjectModel project = WithMain(Flow([Node("in", "flow.entry"), Node("x", "test.noExecutor")], Edge("in", "next", "x")));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => CreateSession(project));
        Assert.Contains("test.noExecutor", error.Message);
    }

    [Fact]
    public async Task UnconnectedTimeoutInModule_IsStuck_HandlerIsAsked_ThenCallerStuckEdgeIsFollowed()
    {
        ProjectModel project = WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"), ("capture", true))],
            Edge("in", "next", "wait")));
        project = project with
        {
            Graph = project.Graph with
            {
                Nodes = project.Graph.Nodes.Add(Node("recover", "flow.return", ("result", "recovered"))),
                Edges = project.Graph.Edges.Add(Edge("call", "stuck", "recover")),
            },
        };
        RecordingStuckHandler handler = new(_ => StuckResolution.Unresolved());
        RunSession session = CreateSession(project, services: new RuntimeServices { StuckHandler = handler });
        List<StuckEventArgs> handled = [];
        session.StuckHandled += (_, e) => handled.Add(e);

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal("recovered", result.Result);
        StuckContext context = Assert.Single(handler.Contexts);
        Assert.Equal(StuckReason.UnconnectedBranch, context.Reason);
        Assert.Equal("Main", context.Module);
        Assert.Equal("wait", context.NodeId);
        Assert.Equal("timeout", context.Branch);
        Assert.Equal(["Main"], context.CallStack);
        Assert.Contains("wait", context.AvailableNodes);
        Assert.True(handler.HadFrame);
        Assert.NotEmpty(context.RecentSteps);
        Assert.Single(handled);
        Assert.Contains(session.History.Snapshot(), x => x.Stuck is not null && x.Stuck.Contains("UnconnectedBranch"));
    }

    [Fact]
    public async Task Stuck_WithoutAnyStuckEdge_EndsStuck()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"))],
            Edge("in", "next", "wait"))));

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
    }

    [Fact]
    public async Task StuckResolution_Retry_ReplaysActionsScaled_ThenRunsTheNodeAgain()
    {
        // The node returns "timeout" until variable ok is set: the handler taps and sets it.
        ProjectModel project = WithMain(Flow(
            [
                Node("in", "flow.entry"),
                Node("check", "control.if", ("condition", "ok")),
                Node("wait", "test.branch", ("branch", "timeout")),
                Node("done", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "check"),
            Edge("check", "false", "wait"),
            Edge("check", "true", "done")));
        project = project with { Variables = [new VariableDefinition { Name = "ok", Type = VariableType.Boolean, Default = JsonSerializer.SerializeToElement(false) }] };
        FakeDevice device = new(screenSize: new Size(200, 100));
        RunSession? session = null;
        RecordingStuckHandler handler = new(context =>
        {
            session!.Variables.Set("ok", true);
            return new StuckResolution
            {
                Kind = StuckResolutionKind.JumpTo,
                NodeId = "check",
                // Normalized 0..1: (0.1, 0.4) on a 200x100 screen is (20, 40).
                Actions = [ReplayAction.Tap(0.1, 0.4), ReplayAction.Back()],
            };
        });
        session = CreateSession(project, device, new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(["tap 20,40", "back"], device.Actions);
    }

    [Fact]
    public async Task StuckResolution_ExitModule_ReturnsTheResultToTheCaller()
    {
        RecordingStuckHandler handler = new(_ => StuckResolution.ExitModule("failure"));
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"))],
            Edge("in", "next", "wait"))), services: new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal("done", result.Result);
        Assert.Contains(session.History.Snapshot(), x => x.NodeId == "end");
    }

    [Fact]
    public async Task StuckResolution_Stop_StopsTheSession()
    {
        RecordingStuckHandler handler = new(_ => StuckResolution.Stop("give up"));
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"))],
            Edge("in", "next", "wait"))), services: new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
        Assert.Equal("give up", result.Message);
    }

    [Fact]
    public async Task Retry_ThatNeverHelps_GivesUpAfterTheAttemptLimit()
    {
        RecordingStuckHandler handler = new(_ => StuckResolution.Retry([]));
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"))],
            Edge("in", "next", "wait"))), services: new RuntimeServices { StuckHandler = handler },
            options: new RunOptions { MaxStuckAttemptsPerNode = 2 });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Equal(2, handler.Contexts.Count);
        Assert.Equal([0, 1], handler.Contexts.Select(x => x.Attempt));
    }

    [Fact]
    public async Task EndlessLoopOnTheSameScreen_IsDetected()
    {
        // a -> b -> a forever, screen never changes.
        RecordingStuckHandler handler = new(_ => StuckResolution.Stop());
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("a", "test.branch", ("capture", true)), Node("b", "test.branch")],
            Edge("in", "next", "a"), Edge("a", "next", "b"), Edge("b", "next", "a"))),
            services: new RuntimeServices { StuckHandler = handler }, options: new RunOptions { MaxCycleRepeats = 5 });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
        Assert.Equal(StuckReason.RepeatedState, Assert.Single(handler.Contexts).Reason);
    }

    [Fact]
    public async Task CommandError_FollowsFailureEdge_WhenConnected_ElseIsStuck()
    {
        RunSession withEdge = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.throw"), Node("ko", "flow.return", ("result", "failure"))],
            Edge("in", "next", "x"), Edge("x", "failure", "ko"))));
        RecordingStuckHandler handler = new(_ => StuckResolution.Unresolved());
        RunSession without = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.throw")],
            Edge("in", "next", "x"))), services: new RuntimeServices { StuckHandler = handler });

        RunResult a = await withEdge.RunAsync(Token);
        RunResult b = await without.RunAsync(Token);

        Assert.Equal(SessionState.Completed, a.State);
        Assert.Contains(withEdge.History.Snapshot(), x => x.Error == "boom");
        Assert.Equal(SessionState.Stuck, b.State);
        Assert.Equal(StuckReason.CommandError, Assert.Single(handler.Contexts).Reason);
    }

    [Fact]
    public async Task StepTimeout_TakesTheTimeoutEdge()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.block"), Node("late", "flow.return", ("result", "failure"))],
            Edge("in", "next", "x"), Edge("x", "timeout", "late"))), options: new RunOptions { StepTimeout = TimeSpan.FromMilliseconds(50) });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Contains(session.History.Snapshot(), x => x.NodeId == "x" && x.Error is not null);
    }

    [Fact]
    public async Task Stop_CancelsTheRunningStep()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.block")], Edge("in", "next", "x"))));
        session.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                session.Stop();
        };

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
    }

    [Fact]
    public async Task ExternalCancellation_Stops()
    {
        using CancellationTokenSource cts = new();
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.block")], Edge("in", "next", "x"))));
        session.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                cts.CancelAfter(20);
        };

        RunResult result = await session.RunAsync(cts.Token);

        Assert.Equal(SessionState.Stopped, result.State);
    }

    [Fact]
    public async Task DeviceDisconnect_EndsDeviceLost()
    {
        FakeDevice device = new();
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("x", "test.block")], Edge("in", "next", "x"))), device);
        session.StepStarted += (_, e) =>
        {
            if (e.NodeId == "x")
                _ = Task.Run(async () => { await Task.Delay(20); device.Kill(); });
        };

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.DeviceLost, result.State);
    }

    [Fact]
    public async Task Pause_HoldsBeforeTheNextStep_UntilResume()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("ok", "flow.return", ("result", "success"))], Edge("in", "next", "ok"))));
        TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, e) =>
        {
            if (e.Current == SessionState.Paused)
                paused.TrySetResult();
        };
        session.Pause();

        Task<RunResult> run = session.RunAsync(Token);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.False(run.IsCompleted);
        Assert.Empty(session.History.Snapshot());
        session.Resume();
        RunResult result = await run.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal(SessionState.Completed, result.State);
    }

    [Fact]
    public async Task RunAsync_Twice_Throws()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("ok", "flow.return", ("result", "success"))], Edge("in", "next", "ok"))));
        await session.RunAsync(Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunAsync(Token));
    }

    [Fact]
    public async Task History_IsBounded_AndExportsJson()
    {
        RunSession session = CreateSession(WithMain(Flow(
            [Node("in", "flow.entry"), Node("loop", "control.loop", ("count", 50)), Node("ok", "flow.return", ("result", "success"))],
            Edge("in", "next", "loop"), Edge("loop", "loop", "loop"), Edge("loop", "done", "ok"))), options: new RunOptions { HistoryCapacity = 10 });

        await session.RunAsync(Token);

        IReadOnlyList<StepRecord> steps = session.History.Snapshot();
        Assert.Equal(10, steps.Count);
        Assert.Equal(session.History.TotalCount, steps[^1].Sequence);
        using JsonDocument json = JsonDocument.Parse(session.History.ToJson());
        Assert.Equal(10, json.RootElement.GetArrayLength());
        Assert.Equal("end", json.RootElement[9].GetProperty("nodeId").GetString());
        Assert.False(json.RootElement[9].TryGetProperty("error", out _));
    }

    [Fact]
    public async Task ModuleVariables_AreLocalToTheCall()
    {
        ModuleModel main = Module("Main", Flow(
            [Node("in", "flow.entry"), Node("set", "data.increment", ("variable", "local")), Node("copy", "data.set", ("variable", "seen"), ("value", "local")), Node("ok", "flow.return", ("result", "success"))],
            Edge("in", "next", "set"), Edge("set", "next", "copy"), Edge("copy", "next", "ok")), "success") with
        {
            Variables = [new VariableDefinition { Name = "local", Type = VariableType.Integer, Default = JsonSerializer.SerializeToElement(10) }],
        };
        GraphModel root = Flow(
            [Node("start", "flow.entry"), Node("c1", "flow.callModule", ("module", "Main")), Node("c2", "flow.callModule", ("module", "Main")), Node("end", "flow.return", ("result", "done"))],
            Edge("start", "next", "c1"), Edge("c1", "success", "c2"), Edge("c2", "success", "end"));
        ProjectModel project = Project(root, main) with { Variables = [new VariableDefinition { Name = "seen", Type = VariableType.Integer }] };
        RunSession session = CreateSession(project);

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(11L, session.Variables.Get("seen"));
        Assert.False(session.Variables.Contains("local"));
    }

    private sealed class RecordingStuckHandler(Func<StuckContext, StuckResolution> decide) : IStuckHandler
    {
        public List<StuckContext> Contexts { get; } = [];

        public bool HadFrame { get; private set; }

        public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
        {
            HadFrame |= context.Frame is { } frame && frame.Size.Width > 0;
            Contexts.Add(context);
            return Task.FromResult(decide(context));
        }
    }
}
