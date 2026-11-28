using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Models;

/// <summary>
/// One node of a graph: a command inside a module, or a module call in the project graph.
/// What the node does is given by <see cref="Type"/>, the type id of a registered command definition.
/// </summary>
public sealed class GraphNode
{
    /// <summary>Unique inside its graph.</summary>
    public required string Id { get; set; }

    /// <summary>Command type id, for example <c>flow.callModule</c> or <c>vision.findImage</c>.</summary>
    public required string Type { get; set; }

    /// <summary>Optional label shown in the Editor instead of the command name.</summary>
    public string? Title { get; set; }

    public NodePosition Position { get; set; }

    /// <summary>
    /// Parameter values by parameter name. Sorted by name so the saved file is stable.
    /// Template paths are relative to the project folder (<c>assets/...</c>, <c>crops/...</c>).
    /// </summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public SortedDictionary<string, JsonNode?> Parameters { get; } = new(StringComparer.Ordinal);

    public GraphNode Clone()
    {
        GraphNode clone = new() { Id = Id, Type = Type, Title = Title, Position = Position };
        foreach (KeyValuePair<string, JsonNode?> parameter in Parameters)
            clone.Parameters[parameter.Key] = parameter.Value?.DeepClone();
        return clone;
    }
}
