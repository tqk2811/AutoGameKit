using System.Text.Json;
using System.Text.Json.Serialization;
using AutoGameKit.Graph.Enums;

namespace AutoGameKit.Graph.Storage.Files;

internal sealed class VariableFile
{
    public required string Name { get; set; }

    public VariableType Type { get; set; }

    public JsonElement? Default { get; set; }

    public string? Description { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
