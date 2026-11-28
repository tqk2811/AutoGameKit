using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets or clears (null) the label of a node.</summary>
public sealed class SetNodeTitleEdit(string? module, string nodeId, string? title) : GraphEdit
{
    private string? _old;

    public override string Description => $"Rename node '{nodeId}' in {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphNode node = GetNode(GetGraph(context, module), nodeId, module);
        _old = node.Title;
        node.Title = title;
    }

    public override void Revert(GraphEditContext context)
        => GetNode(GetGraph(context, module), nodeId, module).Title = _old;
}
