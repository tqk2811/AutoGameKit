using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Moves a node on the canvas.</summary>
public sealed class MoveNodeEdit(string? module, string nodeId, NodePosition position) : GraphEdit
{
    private NodePosition _old;

    public override string Description => $"Move node '{nodeId}' in {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphNode node = GetNode(GetGraph(context, module), nodeId, module);
        _old = node.Position;
        node.Position = position;
    }

    public override void Revert(GraphEditContext context)
        => GetNode(GetGraph(context, module), nodeId, module).Position = _old;
}
