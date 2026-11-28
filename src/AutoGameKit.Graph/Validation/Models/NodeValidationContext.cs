using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>What a command's own check (<see cref="ICommandDefinition.Validate"/>) can look at.</summary>
public sealed record NodeValidationContext
{
    public required ProjectModel Project { get; init; }

    /// <summary>Module holding the node; null when the node is in the project graph.</summary>
    public ModuleModel? Module { get; init; }

    public required GraphNode Node { get; init; }

    /// <summary>Creates an issue located at this node with the code's default severity.</summary>
    public GraphIssue CreateIssue(IssueCode code, string message, string? parameter = null, string? branch = null)
        => GraphIssue.Create(code, message, Module?.Name, Node.Id, branch, parameter);
}
