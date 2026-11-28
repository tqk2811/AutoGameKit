using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Removes the edge of a branch.</summary>
public sealed class DisconnectEdit(string? module, string from, string branch) : GraphEdit
{
    public override string Description => $"Disconnect '{from}'.{branch} in {DescribeScope(module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        GraphModel graph = GetGraph(project, module);
        int index = FindEdgeIndex(graph, from, branch);
        if (index < 0)
            throw new GraphEditException($"Branch '{branch}' of '{from}' is not connected in {DescribeScope(module)}.");
        return project.WithGraph(module, graph with { Edges = graph.Edges.RemoveAt(index) });
    }
}
