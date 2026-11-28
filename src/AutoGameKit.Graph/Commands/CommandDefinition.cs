using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Commands;

/// <summary>
/// Convenience base for commands with a fixed list of branches. Override
/// <see cref="GetBranches"/> when the branches depend on the node.
/// </summary>
public abstract class CommandDefinition : ICommandDefinition
{
    public abstract string TypeId { get; }

    public abstract string DisplayName { get; }

    public abstract string Group { get; }

    public virtual string? Description => null;

    public virtual GraphLevel Levels => GraphLevel.Module;

    public virtual CommandRole Role => CommandRole.Normal;

    public virtual IReadOnlyList<ParameterDefinition> Parameters => [];

    /// <summary>Fixed branches returned by the default <see cref="GetBranches"/>.</summary>
    protected virtual IReadOnlyList<BranchDefinition> Branches => [];

    public virtual IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project) => Branches;

    public virtual IEnumerable<GraphIssue> Validate(NodeValidationContext context) => [];

    public override string ToString() => TypeId;
}
