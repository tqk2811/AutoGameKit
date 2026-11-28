using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Removes a node and every edge from or to it.</summary>
public sealed class RemoveNodeEdit(string? module, string nodeId) : GraphEdit
{
    public override string Description => $"Remove node '{nodeId}' from {DescribeScope(module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        GraphModel graph = GetGraph(project, module);
        int index = GetNodeIndex(graph, nodeId, module);
        return project.WithGraph(module, graph with
        {
            Nodes = graph.Nodes.RemoveAt(index),
            Edges = graph.Edges.RemoveAll(x => x.From == nodeId || x.To == nodeId),
        });
    }
}
