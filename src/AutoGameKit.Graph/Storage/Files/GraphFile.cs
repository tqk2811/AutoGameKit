using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Storage.Files;

internal sealed class GraphFile
{
    public List<NodeFile> Nodes { get; set; } = [];

    public List<EdgeFile> Edges { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
