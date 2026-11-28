using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Storage.Files;

/// <summary>
/// Layout of <c>project.json</c>. The file types are mutable because System.Text.Json fills
/// <see cref="JsonExtensionDataAttribute"/> only into a mutable dictionary; <see cref="GraphJson"/>
/// maps them to and from the immutable model. Property order is the order in the file.
/// </summary>
internal sealed class ProjectFile
{
    public int SchemaVersion { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public SortedDictionary<string, JsonElement> Settings { get; set; } = new(StringComparer.Ordinal);

    public List<VariableFile> Variables { get; set; } = [];

    public GraphFile Graph { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
