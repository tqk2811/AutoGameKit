using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Removes a node and every edge from or to it. Undo restores both at their old positions.</summary>
public sealed class RemoveNodeEdit(string? module, string nodeId) : GraphEdit
{
    private GraphNode? _removed;
    private int _index;
    private List<(int Index, GraphEdge Edge)> _removedEdges = [];

    public override string Description => $"Remove node '{nodeId}' from {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, module);
        GraphNode node = GetNode(graph, nodeId, module);
        _index = graph.Nodes.IndexOf(node);
        _removed = node;
        _removedEdges = graph.Edges
            .Select((edge, index) => (index, edge))
            .Where(x => x.edge.From == nodeId || x.edge.To == nodeId)
            .ToList();
        graph.Nodes.RemoveAt(_index);
        graph.Edges.RemoveAll(x => x.From == nodeId || x.To == nodeId);
    }

    public override void Revert(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, module);
        graph.Nodes.Insert(_index, _removed!);
        foreach ((int index, GraphEdge edge) in _removedEdges)
            graph.Edges.Insert(index, edge);
    }
}
