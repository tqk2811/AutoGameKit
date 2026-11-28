using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets or clears (null) the label of a node.</summary>
public sealed class SetNodeTitleEdit(string? module, string nodeId, string? title) : GraphEdit
{
    public override string Description => $"Rename node '{nodeId}' in {DescribeScope(module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
        => UpdateNode(project, module, nodeId, x => x with { Title = title });
}
