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
    public async Task SessionEndingBeforeAnyEvidence_IsUnknown()
    {
        // Exit Main with "success": the caller goes on to the project's end, no progress event, no new stuck.
        ObservingHandler handler = new(_ => StuckResolution.ExitModule("success"));

        RunResult result = await CreateSession(handler).RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal([StuckOutcome.Unknown], handler.Outcomes.Select(x => x.Outcome).ToArray());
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
        public int Calls { get; private set; }

        public List<(StuckContext Context, StuckResolution Resolution, StuckOutcome Outcome)> Outcomes { get; } = [];

        public bool Throw { get; init; }

        public bool Hang { get; init; }

        public TaskCompletionSource<bool> ObserverCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
        {
            Calls++;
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
