using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Storage.Files;

internal sealed class EdgeFile
{
    public required string From { get; set; }

    public required string Branch { get; set; }

    public required string To { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
