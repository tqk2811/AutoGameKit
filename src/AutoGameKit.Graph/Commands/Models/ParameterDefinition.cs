using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands.Enums;

namespace AutoGameKit.Graph.Commands.Models;

/// <summary>Declares one parameter of a command (one row of the Editor property panel).</summary>
public sealed record ParameterDefinition
{
    /// <summary>Key in <c>GraphNode.Parameters</c>; stable, saved in files.</summary>
    public required string Name { get; init; }

    public required string DisplayName { get; init; }

    public required ParameterKind Kind { get; init; }

    /// <summary>A required parameter without value (and without <see cref="Default"/>) is a validation error.</summary>
    public bool Required { get; init; }

    /// <summary>Value used when the node does not set the parameter. Must match <see cref="Kind"/>.</summary>
    public JsonNode? Default { get; init; }

    /// <summary>Allowed values when <see cref="Kind"/> is <see cref="ParameterKind.Enum"/>.</summary>
    public IReadOnlyList<string>? EnumValues { get; init; }

    public string? Description { get; init; }
}
