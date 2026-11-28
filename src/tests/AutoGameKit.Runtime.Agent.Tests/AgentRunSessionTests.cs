using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Agent.Tests;

internal sealed class ThrowingOutcomeStore : AutoGameKit.Agent.Interfaces.ISituationStore
{
    private readonly InMemorySituationStore _inner = new();

    public Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default) => _inner.SaveAsync(record, cancellationToken);

    public Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) => _inner.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default) => _inner.SearchAsync(query, cancellationToken);

    public Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("store down");

    public Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default) => _inner.SetStatusAsync(id, status, cancellationToken);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) => _inner.DeleteAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default)
        => _inner.ListAsync(projectId, status, cancellationToken);
}

internal sealed class LambdaStuckHandler(Func<StuckContext, StuckResolution> decide) : Interfaces.IStuckHandler
{
    public Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken) => Task.FromResult(decide(context));
}

/// <summary>The adapter driven by a real <see cref="RunSession"/>.</summary>
public sealed class AgentRunSessionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly InMemorySituationStore _store = new();
    private readonly FakeAdvisor _advisor = new();

    private static ProjectModel StuckInMain()
        => WithMain(Flow(
            [Node("in", "flow.entry"), Node("wait", "test.branch", ("branch", "timeout"), ("capture", true))],
            Edge("in", "next", "wait")));

    [Fact]
    public async Task StuckInModule_AdvisorSeesOnlyTheModuleNodes()
    {
        AgentStuckHandler handler = new(new FakeEmbedder(), _store, _advisor);
        RunSession session = new(Compile(StuckInMain()), new FakeDevice(), Catalog.Executors,
            new RuntimeServices { StuckHandler = handler }, new RunOptions { MaxStuckAttemptsPerNode = 1 });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Stuck, result.State);
        VisionAdviceRequest request = Assert.IsType<VisionAdviceRequest>(_advisor.LastRequest);
        Assert.Equal("Main", request.Context.ModuleId);
        Assert.Equal("wait", request.Context.NodeId);
        // The project graph has "start", "call" and "end": none of them is a jump target inside Main.
        Assert.Equal(["in", "wait"], request.AvailableNodes.Order().ToArray());
    }

    private async Task<SituationRecord> SaveApprovedAsync(params AgentAction[] actions)
    {
        SituationRecord record = new()
        {
            Id = Guid.NewGuid(),
            Embedding = FakeEmbedder.Vector,
            Context = new SituationContext { ProjectId = "Test", ModuleId = "Main", ScreenWidth = 20, ScreenHeight = 10 },
            Actions = actions,
            Source = SituationSource.Human,
            Status = SituationStatus.Approved,
        };
        await _store.SaveAsync(record, Token);
        return record;
    }

    private static ProjectModel StuckThenOk()
        => WithMain(Flow(
            [
                Node("in", "flow.entry"),
                Node("wait", "test.branch", ("branch", "timeout"), ("capture", true)),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "wait")));

    [Fact]
    public async Task ReplayedPatternThatGetsOut_ScoresASuccess()
    {
        SituationRecord pattern = await SaveApprovedAsync(new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "ok" });
        AgentStuckHandler handler = new(new FakeEmbedder(), _store, null);
        RunSession session = new(Compile(StuckThenOk()), new FakeDevice(), Catalog.Executors, new RuntimeServices { StuckHandler = handler });

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        SituationRecord? scored = await _store.GetAsync(pattern.Id, Token);
        Assert.Equal((1, 0), (scored!.SuccessCount, scored.FailureCount));
    }

    [Fact]
    public async Task ReplayedPatternStuckAgain_ScoresAFailure()
    {
        SituationRecord pattern = await SaveApprovedAsync(new AgentAction { Kind = AgentActionKind.Back });
        AgentStuckHandler handler = new(new FakeEmbedder(), _store, null);
        RunSession session = new(Compile(StuckThenOk()), new FakeDevice(), Catalog.Executors, new RuntimeServices { StuckHandler = handler },
            new RunOptions { MaxStuckAttemptsPerNode = 1 });

        await session.RunAsync(Token);

        SituationRecord? scored = await _store.GetAsync(pattern.Id, Token);
        Assert.Equal((0, 1), (scored!.SuccessCount, scored.FailureCount));
    }

    [Fact]
    public async Task Outcome_StoreFailure_IsSwallowed()
    {
        AgentStuckHandler handler = new(new FakeEmbedder(), new ThrowingOutcomeStore(), null);
        StuckResolution resolution = StuckResolution.Retry([ReplayAction.Back()]) with { Tag = Guid.NewGuid() };

        await handler.OnOutcomeAsync(new StuckContext
        {
            SessionId = "s", DeviceKey = "d", ProjectName = "p", Revision = 1, Reason = StuckReason.NoProgress, Message = "m",
            NodeId = "n", NodeType = "t", CallStack = [], RecentSteps = [], Variables = new Dictionary<string, object?>(), AiBudget = new FakeBudget(1),
        }, resolution, StuckOutcome.Escaped, Token);
    }

    [Fact]
    public async Task StuckContext_CarriesTheProjectDirectoryOfTheRun()
    {
        string directory = Path.Combine(Path.GetTempPath(), "agk-project-" + Guid.NewGuid().ToString("N"));
        List<StuckContext> contexts = [];
        RunSession session = new(Compile(StuckInMain()).WithProjectDirectory(directory), new FakeDevice(), Catalog.Executors,
            new RuntimeServices { StuckHandler = new LambdaStuckHandler(x => { contexts.Add(x); return StuckResolution.Unresolved(); }) });

        await session.RunAsync(Token);

        Assert.Equal(directory, Assert.Single(contexts).ProjectDirectory);
    }
}
