using System.Text.Json.Nodes;
using AutoGameKit.Graph.Enums;

namespace AutoGameKit.Graph.Models;

/// <summary>
/// A variable declared by the project (visible to every module) or by one module. Each device run
/// keeps its own values; the graph only stores the declaration and the initial value.
/// </summary>
public sealed record VariableDefinition
{
    public required string Name { get; init; }

    public VariableType Type { get; init; }

    public JsonNode? Default { get; init; }

    public string? Description { get; init; }

    public VariableDefinition DeepCopy() => this with { Default = Default?.DeepClone() };
}
