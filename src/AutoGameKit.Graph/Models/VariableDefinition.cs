using System.Collections.Immutable;
using System.Text.Json;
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

    public JsonElement? Default { get; init; }

    public string? Description { get; init; }

    /// <summary>Unknown JSON properties of the file, kept so a save does not drop them.</summary>
    public ImmutableSortedDictionary<string, JsonElement> ExtensionData
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;
}
