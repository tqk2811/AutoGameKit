using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Connects a branch to a node, replacing the edge the branch had. Both nodes must exist; whether
/// the branch is declared by the source command is left to the validator (an unknown branch is
/// reported and blocks running, but the edge is kept so the author can fix it).
/// </summary>
public sealed class ConnectEdit(string? module, string from, string branch, string to) : GraphEdit
{
    public override string Description => $"Connect '{from}'.{branch} -> '{to}' in {DescribeScope(module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        GraphModel graph = GetGraph(project, module);
        GetNodeIndex(graph, from, module);
        GetNodeIndex(graph, to, module);
        if (string.IsNullOrWhiteSpace(branch))
            throw new GraphEditException("The branch id is empty.");

        GraphEdge edge = new() { From = from, Branch = branch, To = to };
        int index = FindEdgeIndex(graph, from, branch);
        return project.WithGraph(module, graph with
        {
            Edges = index >= 0 ? graph.Edges.SetItem(index, edge) : graph.Edges.Add(edge),
        });
    }
}
