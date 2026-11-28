using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Storage.Files;

/// <summary>Layout of <c>modules/&lt;name&gt;.json</c> (see <see cref="ProjectFile"/>).</summary>
internal sealed class ModuleFile
{
    public int SchemaVersion { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public List<string> Outputs { get; set; } = [];

    public List<VariableFile> Variables { get; set; } = [];

    public GraphFile Graph { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
