using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Connects a branch to a node, replacing the edge the branch had. Whether both nodes exist and the
/// branch is declared is left to the validator, which rejects the edit otherwise.
/// </summary>
public sealed class ConnectEdit(string? module, string from, string branch, string to) : GraphEdit
{
    private int _replacedIndex = -1;
    private GraphEdge? _replaced;

    public override string Description => $"Connect '{from}'.{branch} -> '{to}' in {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, module);
        GraphEdge edge = new() { From = from, Branch = branch, To = to };
        _replacedIndex = graph.Edges.FindIndex(x => x.From == from && x.Branch == branch);
        if (_replacedIndex >= 0)
        {
            _replaced = graph.Edges[_replacedIndex];
            graph.Edges[_replacedIndex] = edge;
        }
        else
        {
            _replaced = null;
            graph.Edges.Add(edge);
        }
    }

    public override void Revert(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, module);
        if (_replaced is not null)
            graph.Edges[_replacedIndex] = _replaced;
        else
            graph.Edges.RemoveAt(graph.Edges.FindLastIndex(x => x.From == from && x.Branch == branch));
    }
}
