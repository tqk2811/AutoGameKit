using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Models;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>Runs nodes in a module "Main" whose listed branches each return their own name as the run result.</summary>
internal static class NodeRunner
{
    public static async Task<(RunResult Result, RunSession Session)> RunAsync(IReadOnlyList<GraphNode> nodes, IReadOnlyList<string> branches,
        FakeDevice? device = null, RuntimeServices? services = null, ProjectModel? template = null, RunOptions? options = null)
    {
        // entry -> nodes[0] -> nodes[1] ... (via "next") ; the last node's branches -> return <branch>.
        List<GraphNode> all = [Node("in", "flow.entry"), .. nodes];
        List<GraphEdge> edges = [Edge("in", "next", nodes[0].Id)];
        for (int i = 0; i + 1 < nodes.Count; i++)
            edges.Add(Edge(nodes[i].Id, "next", nodes[i + 1].Id));
        foreach (string branch in branches)
        {
            all.Add(Node("r_" + branch, "flow.return", ("result", branch)));
            edges.Add(Edge(nodes[^1].Id, branch, "r_" + branch));
        }
        ModuleModel module = Module("Main", Flow([.. all], [.. edges]), [.. branches]);
        List<GraphNode> rootNodes = [Node("start", "flow.entry"), Node("call", "flow.callModule", ("module", "Main"))];
        List<GraphEdge> rootEdges = [Edge("start", "next", "call")];
        foreach (string branch in branches)
        {
            rootNodes.Add(Node("end_" + branch, "flow.return", ("result", branch)));
            rootEdges.Add(Edge("call", branch, "end_" + branch));
        }
        ProjectModel project = (template ?? Project(GraphModel.Empty)) with
        {
            Graph = Flow([.. rootNodes], [.. rootEdges]),
            Modules = ProjectModel.CreateModules([module]),
        };
        RunSession session = new(Compile(project), device ?? new FakeDevice(), Catalog.Executors, services, options);
        RunResult result = await session.RunAsync(TestContext.Current.CancellationToken);
        return (result, session);
    }
}
