using System.Text.Json;
using System.Text.Json.Serialization;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Storage.Files;

internal sealed class NodeFile
{
    public required string Id { get; set; }

    public required string Type { get; set; }

    public string? Title { get; set; }

    public NodePosition Position { get; set; }

    public SortedDictionary<string, JsonElement> Parameters { get; set; } = new(StringComparer.Ordinal);

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
