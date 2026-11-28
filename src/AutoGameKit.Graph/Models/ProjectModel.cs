using System.Collections.Immutable;
using System.Text.Json;

namespace AutoGameKit.Graph.Models;

/// <summary>
/// A script project: the module graph and settings saved in <c>project.json</c>, plus the modules
/// saved one per file in <c>modules/</c>. Every device running the same game shares one project;
/// per-device state belongs to Runtime.
/// <para>
/// Immutable, like every model record: a change makes a new instance sharing the unchanged parts,
/// so a snapshot can be kept, read from any thread and compared by reference.
/// </para>
/// </summary>
public sealed record ProjectModel
{
    public const int CurrentSchemaVersion = 1;

    private static readonly ImmutableSortedDictionary<string, ModuleModel> _emptyModules
        = ImmutableSortedDictionary.Create<string, ModuleModel>(StringComparer.OrdinalIgnoreCase);

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Free-form project settings, sorted by ordinal key so the saved file is stable.</summary>
    public ImmutableSortedDictionary<string, JsonElement> Settings
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    /// <summary>Variables visible to every module.</summary>
    public ImmutableArray<VariableDefinition> Variables { get; init; } = [];

    /// <summary>The module graph: <c>flow.entry</c>, <c>flow.callModule</c> and <c>flow.return</c> nodes.</summary>
    public GraphModel Graph { get; init; } = GraphModel.Empty;

    /// <summary>
    /// Modules by name, case-insensitive like the Windows file system that stores them. The key is
    /// always the module's <see cref="ModuleModel.Name"/>: build the map with <see cref="CreateModules"/>
    /// or <see cref="WithModule"/>. Not part of <c>project.json</c>: each module has its own file.
    /// </summary>
    public ImmutableSortedDictionary<string, ModuleModel> Modules
    {
        get;
        init => field = value is null ? _emptyModules : value.WithComparers(StringComparer.OrdinalIgnoreCase);
    } = _emptyModules;

    /// <summary>Unknown JSON properties of <c>project.json</c>, kept so a save does not drop them.</summary>
    public ImmutableSortedDictionary<string, JsonElement> ExtensionData
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    /// <summary>Module map keyed by module name.</summary>
    /// <exception cref="ArgumentException">Two modules have the same name (ignoring case).</exception>
    public static ImmutableSortedDictionary<string, ModuleModel> CreateModules(IEnumerable<ModuleModel> modules)
        => _emptyModules.AddRange(modules.Select(x => KeyValuePair.Create(x.Name, x)));

    /// <summary>Returns the project graph when <paramref name="module"/> is null, else that module's graph.</summary>
    public GraphModel GetGraph(string? module)
    {
        if (module is null)
            return Graph;
        return Modules.TryGetValue(module, out ModuleModel? found)
            ? found.Graph
            : throw new KeyNotFoundException($"Module '{module}' does not exist.");
    }

    /// <summary>Copy with the graph of <paramref name="module"/> (the project graph when null) replaced.</summary>
    public ProjectModel WithGraph(string? module, GraphModel graph)
    {
        if (module is null)
            return this with { Graph = graph };
        ModuleModel found = Modules.TryGetValue(module, out ModuleModel? value)
            ? value
            : throw new KeyNotFoundException($"Module '{module}' does not exist.");
        return WithModule(found with { Graph = graph });
    }

    /// <summary>Copy with <paramref name="module"/> added, or replacing the module of the same name.</summary>
    public ProjectModel WithModule(ModuleModel module)
        => this with { Modules = Modules.Remove(module.Name).Add(module.Name, module) };
}
