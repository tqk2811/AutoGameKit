using System.Collections.Immutable;
using System.Text.Json;

namespace AutoGameKit.Graph.Models;

/// <summary>
/// One node of a graph: a command inside a module, or a module call in the project graph.
/// What the node does is given by <see cref="Type"/>, the type id of a registered command definition.
/// Immutable: change it with <c>with</c>.
/// </summary>
public sealed record GraphNode
{
    /// <summary>Unique inside its graph.</summary>
    public required string Id { get; init; }

    /// <summary>Command type id, for example <c>flow.callModule</c> or <c>vision.findImage</c>.</summary>
    public required string Type { get; init; }

    /// <summary>Optional label shown in the Editor instead of the command name.</summary>
    public string? Title { get; init; }

    public NodePosition Position { get; init; }

    /// <summary>
    /// Parameter values by parameter name, sorted by ordinal name so the saved file is stable.
    /// Template paths are relative to the project folder (<c>assets/...</c>, <c>crops/...</c>).
    /// </summary>
    public ImmutableSortedDictionary<string, JsonElement> Parameters
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    /// <summary>Unknown JSON properties of the file, kept so a save does not drop them.</summary>
    public ImmutableSortedDictionary<string, JsonElement> ExtensionData
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    /// <summary>String value of a parameter, or null when it is not set or not a string.</summary>
    public string? GetString(string parameter)
        => Parameters.TryGetValue(parameter, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
