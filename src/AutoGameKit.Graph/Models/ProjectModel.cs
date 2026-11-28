using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Models;

/// <summary>
/// A script project: the module graph and settings saved in <c>project.json</c>, plus the modules
/// saved one per file in <c>modules/</c>. Every device running the same game shares one project;
/// per-device state belongs to Runtime.
/// </summary>
public sealed class ProjectModel
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Free-form project settings, sorted by key so the saved file is stable.</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public SortedDictionary<string, JsonNode?> Settings { get; } = new(StringComparer.Ordinal);

    /// <summary>Variables visible to every module.</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<VariableDefinition> Variables { get; } = [];

    /// <summary>The module graph: <c>flow.entry</c>, <c>flow.callModule</c> and <c>flow.return</c> nodes.</summary>
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public GraphModel Graph { get; } = new();

    /// <summary>
    /// Modules by name, case-insensitive like the Windows file system that stores them.
    /// Not part of <c>project.json</c>: each module has its own file.
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, ModuleModel> Modules { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the project graph when <paramref name="module"/> is null, else that module's graph.</summary>
    public GraphModel GetGraph(string? module)
    {
        if (module is null)
            return Graph;
        return Modules.TryGetValue(module, out ModuleModel? found)
            ? found.Graph
            : throw new KeyNotFoundException($"Module '{module}' does not exist.");
    }

    public ProjectModel Clone()
    {
        ProjectModel clone = new() { SchemaVersion = SchemaVersion, Name = Name, Description = Description };
        foreach (KeyValuePair<string, JsonNode?> setting in Settings)
            clone.Settings[setting.Key] = setting.Value?.DeepClone();
        clone.Variables.AddRange(Variables.Select(x => x.DeepCopy()));
        clone.Graph.Nodes.AddRange(Graph.Nodes.Select(x => x.Clone()));
        clone.Graph.Edges.AddRange(Graph.Edges);
        foreach (ModuleModel module in Modules.Values)
            clone.Modules[module.Name] = module.Clone();
        return clone;
    }
}
