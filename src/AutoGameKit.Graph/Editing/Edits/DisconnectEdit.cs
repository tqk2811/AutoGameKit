using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Removes the edge of a branch.</summary>
public sealed class DisconnectEdit(string? module, string from, string branch) : GraphEdit
{
    private int _index;
    private GraphEdge? _removed;

    public override string Description => $"Disconnect '{from}'.{branch} in {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, module);
        _index = graph.Edges.FindIndex(x => x.From == from && x.Branch == branch);
        if (_index < 0)
            throw new GraphEditException($"Branch '{branch}' of '{from}' is not connected in {DescribeScope(module)}.");
        _removed = graph.Edges[_index];
        graph.Edges.RemoveAt(_index);
    }

    public override void Revert(GraphEditContext context)
        => GetGraph(context, module).Edges.Insert(_index, _removed!);
}
