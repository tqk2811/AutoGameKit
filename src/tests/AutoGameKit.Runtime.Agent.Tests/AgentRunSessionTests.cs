using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Agent.Tests;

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
}
