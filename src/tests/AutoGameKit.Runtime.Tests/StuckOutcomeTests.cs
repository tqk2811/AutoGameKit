using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

public class StuckOutcomeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Main: in -> wait (unconnected timeout = stuck); "ok" returns success but nothing leads to it.
    private static ProjectModel StuckThenOk()
        => WithMain(Flow(
            [
                Node("in", "flow.entry"),
                Node("wait", "test.branch", ("branch", "timeout"), ("capture", true)),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "wait")));

    private static RunSession CreateSession(IStuckHandler handler, FakeDevice? device = null, RunOptions? options = null)
        => new(Compile(StuckThenOk()), device ?? new FakeDevice(), Catalog.Executors, new RuntimeServices { StuckHandler = handler }, options);

    [Fact]
    public async Task JumpThatGetsOut_IsEscaped_WithTheSameResolutionAndTag()
    {
        StuckResolution jump = StuckResolution.JumpTo(null, "ok") with { Tag = 42 };
        ObservingHandler handler = new(_ => jump);

        RunResult result = await CreateSession(handler).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        (StuckContext context, StuckResolution resolution, StuckOutcome outcome) = Assert.Single(handler.Outcomes);
        Assert.Equal(StuckOutcome.Escaped, outcome);
        Assert.Same(jump, resolution);
        Assert.Equal(42, resolution.Tag);
        Assert.Equal("wait", context.NodeId);
        Assert.Null(context.Frame);
    }

    [Fact]
    public async Task RetryStuckAtTheSameNode_IsStuckAgain_EachTime()
    {
        ObservingHandler handler = new(_ => StuckResolution.Retry([]));

        RunResult result = await CreateSession(handler, options: new RunOptions { MaxStuckAttemptsPerNode = 2 }).RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.Equal(2, handler.Calls);
        Assert.Equal([StuckOutcome.StuckAgain, StuckOutcome.StuckAgain], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task JumpNowhere_IsReplayFailed()
    {
        ObservingHandler handler = new(_ => StuckResolution.JumpTo(null, "nowhere"));

        await CreateSession(handler, options: new RunOptions { MaxStuckAttemptsPerNode = 1 }).RunAsync(Token);

        Assert.Equal([StuckOutcome.ReplayFailed], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task ReplayFailingOnTheDevice_IsReplayFailed()
    {
        ObservingHandler handler = new(_ => StuckResolution.Retry([ReplayAction.Tap(0.5, 0.5)]));
        FakeDevice device = new() { FailTaps = true };

        await CreateSession(handler, device, new RunOptions { MaxStuckAttemptsPerNode = 1 }).RunAsync(Token);

        Assert.Equal([StuckOutcome.ReplayFailed], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task ExitModuleOutsideTheProjectGraph_IsEscaped()
    {
        // Exit Main with "success": leaving the module with a result is a module return, real progress.
        ObservingHandler handler = new(_ => StuckResolution.ExitModule("success"));

        RunResult result = await CreateSession(handler).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal([StuckOutcome.Escaped], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task SessionEndingBeforeAnyEvidence_IsUnknown()
    {
        // Retry a loop, then the session is stopped before the escape is confirmed.
        RunSession? session = null;
        ObservingHandler handler = new(_ =>
        {
            session!.Stop();
            return StuckResolution.Retry([]);
        });
        session = LoopSession(handler, new RunOptions { MaxCycleRepeats = 3 });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stopped, result.State);
        Assert.Equal([StuckOutcome.Unknown], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    // Main: in -> a -> a ... (one node looping on a static screen) or in -> a -> b -> a ... (two-node cycle).
    private static RunSession LoopSession(IStuckHandler handler, RunOptions options, bool twoNodes = false)
        => new(Compile(WithMain(twoNodes
                ? Flow([Node("in", "flow.entry"), Node("a", "test.branch", ("capture", true)), Node("b", "test.branch")],
                    Edge("in", "next", "a"), Edge("a", "next", "b"), Edge("b", "next", "a"))
                : Flow([Node("in", "flow.entry"), Node("a", "test.branch", ("capture", true))],
                    Edge("in", "next", "a"), Edge("a", "next", "a")))),
            new FakeDevice(), Catalog.Executors, new RuntimeServices { StuckHandler = handler }, options);

    [Fact]
    public async Task RetryOfARepeatedState_OnAnUnchangedScreen_IsStuckAgain()
    {
        ObservingHandler handler = new(_ => StuckResolution.Retry([]));

        RunResult result = await LoopSession(handler, new RunOptions { MaxCycleRepeats = 3, MaxStuckAttemptsPerNode = 2 }).RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        Assert.All(handler.Contexts, x => Assert.Equal(StuckReason.RepeatedState, x.Reason));
        Assert.Equal([StuckOutcome.StuckAgain, StuckOutcome.StuckAgain], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task RepeatedStateAgain_AtAnotherNodeOfTheCycle_IsStuckAgain()
    {
        ObservingHandler handler = new(_ => StuckResolution.Retry([]));

        await LoopSession(handler, new RunOptions { MaxCycleRepeats = 3, MaxStuckHandlerCalls = 2 }, twoNodes: true).RunAsync(Token);

        // The cycle is reported at its last node: b first, then a after the retry restarted the counting at b.
        Assert.Equal(["b", "a"], handler.Contexts.Select(x => x.NodeId).ToArray());
        Assert.Equal(StuckOutcome.StuckAgain, handler.Outcomes[0].Outcome);
    }

    [Fact]
    public async Task RetryOfARepeatedState_RunningEnoughStepsWithoutANewStuck_IsEscaped()
    {
        ObservingHandler handler = new(_ => StuckResolution.Retry([]));

        await LoopSession(handler, new RunOptions { MaxCycleRepeats = 3, StuckEscapeSteps = 2, MaxStuckAttemptsPerNode = 2 }).RunAsync(Token);

        Assert.Equal([StuckOutcome.Escaped, StuckOutcome.Escaped], handler.Outcomes.Select(x => x.Outcome).ToArray());
    }

    [Fact]
    public async Task UnresolvedOrStop_IsNotObserved()
    {
        ObservingHandler handler = new(_ => StuckResolution.Unresolved());

        await CreateSession(handler).RunAsync(Token);

        Assert.Equal(1, handler.Calls);
        Assert.Empty(handler.Outcomes);
    }

    [Fact]
    public async Task FailingObserver_DoesNotHurtTheSession()
    {
        ObservingHandler handler = new(_ => StuckResolution.JumpTo(null, "ok")) { Throw = true };

        RunResult result = await CreateSession(handler).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Single(handler.Outcomes);
    }

    [Fact]
    public async Task ZeroOutcomeTimeout_NeverCallsTheObserver()
    {
        ObservingHandler handler = new(_ => StuckResolution.JumpTo(null, "ok"));

        RunResult result = await CreateSession(handler, options: new RunOptions { StuckOutcomeTimeout = TimeSpan.Zero }).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(1, handler.Calls);
        Assert.Empty(handler.Outcomes);
    }

    [Fact]
    public async Task HangingObserver_IsAbandonedAfterTheTimeout()
    {
        ObservingHandler handler = new(_ => StuckResolution.JumpTo(null, "ok")) { Hang = true };

        RunResult result = await CreateSession(handler, options: new RunOptions { StuckOutcomeTimeout = TimeSpan.FromMilliseconds(100) }).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Single(handler.Outcomes);
        Assert.True(await handler.ObserverCancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }

    private sealed class ObservingHandler(Func<StuckContext, StuckResolution> decide) : IStuckHandler, IStuckOutcomeObserver
    {
        public int Calls => Contexts.Count;

        public List<StuckContext> Contexts { get; } = [];

        public List<(StuckContext Context, StuckResolution Resolution, StuckOutcome Outcome)> Outcomes { get; } = [];

        public bool Throw { get; init; }

        public bool Hang { get; init; }

        public TaskCompletionSource<bool> ObserverCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
        {
            Contexts.Add(context);
            return Task.FromResult(decide(context));
        }

        public async Task OnOutcomeAsync(StuckContext context, StuckResolution resolution, StuckOutcome outcome, CancellationToken cancellationToken)
        {
            Outcomes.Add((context, resolution, outcome));
            if (Throw)
                throw new InvalidOperationException("observer bug");
            if (Hang)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    ObserverCancelled.TrySetResult(true);
                }
            }
        }
    }
}
