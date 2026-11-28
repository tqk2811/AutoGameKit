using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Moves a node on the canvas. <c>GraphDocument</c> may merge consecutive moves of the same node
/// into one undo step (see <c>GraphDocumentOptions.MoveMergeWindow</c>).
/// </summary>
public sealed class MoveNodeEdit(string? module, string nodeId, NodePosition position) : GraphEdit
{
    public string? Module { get; } = module;

    public string NodeId { get; } = nodeId;

    public NodePosition Position { get; } = position;

    public override string Description => $"Move node '{NodeId}' in {DescribeScope(Module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
        => UpdateNode(project, Module, NodeId, x => x with { Position = Position });

    /// <summary>True when both edits move the same node.</summary>
    public bool IsSameNode(MoveNodeEdit other)
        => string.Equals(Module, other.Module, StringComparison.OrdinalIgnoreCase) && NodeId == other.NodeId;
}
