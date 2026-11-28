using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage.Files;

namespace AutoGameKit.Graph.Storage;

/// <summary>
/// JSON format of <c>project.json</c> and <c>modules/*.json</c>: camelCase, 2-space indent, LF line
/// ends, enums as camelCase strings, null properties omitted, non-ASCII text kept readable, so the
/// files diff well in git. Property order is the declaration order of the file types; dictionaries
/// are sorted by ordinal key. Properties this build does not know (written by a newer build or a
/// plugin) are kept in <c>ExtensionData</c> and written back, sorted, after the known ones.
/// </summary>
public static class GraphJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            IndentSize = 2,
            // Fixed so the bytes do not depend on the OS that saved the file.
            NewLine = "\n",
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            // Keeps Vietnamese text readable in diffs instead of \uXXXX escapes. The files are not HTML.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    public static string SerializeProject(ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return Serialize(new ProjectFile
        {
            SchemaVersion = project.SchemaVersion,
            Name = project.Name,
            Description = project.Description,
            Settings = ToFile(project.Settings),
            Variables = project.Variables.Select(ToFile).ToList(),
            Graph = ToFile(project.Graph),
            ExtensionData = ToExtension(project.ExtensionData),
        });
    }

    public static string SerializeModule(ModuleModel module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Serialize(new ModuleFile
        {
            SchemaVersion = module.SchemaVersion,
            Name = module.Name,
            Description = module.Description,
            Outputs = [.. module.Outputs],
            Variables = module.Variables.Select(ToFile).ToList(),
            Graph = ToFile(module.Graph),
            ExtensionData = ToExtension(module.ExtensionData),
        });
    }

    /// <summary>Reads <c>project.json</c>. <see cref="ProjectModel.Modules"/> stays empty.</summary>
    public static ProjectModel DeserializeProject(string json, string? filePath = null)
    {
        ProjectFile file = Deserialize<ProjectFile>(json, ProjectModel.CurrentSchemaVersion, filePath);
        return new ProjectModel
        {
            SchemaVersion = file.SchemaVersion,
            Name = file.Name,
            Description = file.Description,
            Settings = ToModel(file.Settings),
            Variables = [.. (file.Variables ?? []).Select(ToModel)],
            Graph = ToModel(file.Graph),
            ExtensionData = ToModel(file.ExtensionData),
        };
    }

    public static ModuleModel DeserializeModule(string json, string? filePath = null)
    {
        ModuleFile file = Deserialize<ModuleFile>(json, ModuleModel.CurrentSchemaVersion, filePath);
        return new ModuleModel
        {
            SchemaVersion = file.SchemaVersion,
            Name = file.Name,
            Description = file.Description,
            Outputs = [.. file.Outputs ?? []],
            Variables = [.. (file.Variables ?? []).Select(ToModel)],
            Graph = ToModel(file.Graph),
            ExtensionData = ToModel(file.ExtensionData),
        };
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options) + "\n";

    private static T Deserialize<T>(string json, int currentVersion, string? filePath)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException ex)
        {
            throw new GraphFormatException($"Invalid JSON: {ex.Message}", filePath, ex);
        }

        if (root is not JsonObject obj)
            throw new GraphFormatException("The root must be a JSON object.", filePath);
        if (obj["schemaVersion"] is not JsonValue versionNode || !versionNode.TryGetValue(out int version))
            throw new GraphFormatException("Missing or invalid 'schemaVersion'.", filePath);
        if (version < 1 || version > currentVersion)
        {
            throw new GraphFormatException(
                $"Schema version {version} is not supported (this build reads 1 to {currentVersion}).", filePath);
        }

        // Migrations from older versions go here when the schema changes.
        try
        {
            return obj.Deserialize<T>(Options)
                ?? throw new GraphFormatException("The file is empty.", filePath);
        }
        catch (JsonException ex)
        {
            throw new GraphFormatException(ex.Message, filePath, ex);
        }
    }

    private static GraphFile ToFile(GraphModel graph) => new()
    {
        Nodes = graph.Nodes.Select(x => new NodeFile
        {
            Id = x.Id,
            Type = x.Type,
            Title = x.Title,
            Position = x.Position,
            Parameters = ToFile(x.Parameters),
            ExtensionData = ToExtension(x.ExtensionData),
        }).ToList(),
        Edges = graph.Edges.Select(x => new EdgeFile
        {
            From = x.From,
            Branch = x.Branch,
            To = x.To,
            ExtensionData = ToExtension(x.ExtensionData),
        }).ToList(),
        ExtensionData = ToExtension(graph.ExtensionData),
    };

    private static GraphModel ToModel(GraphFile? graph)
    {
        if (graph is null)
            return GraphModel.Empty;
        return new GraphModel
        {
            Nodes = [.. (graph.Nodes ?? []).Select(x => new GraphNode
            {
                Id = x.Id,
                Type = x.Type,
                Title = x.Title,
                Position = x.Position,
                Parameters = ToModel(x.Parameters),
                ExtensionData = ToModel(x.ExtensionData),
            })],
            Edges = [.. (graph.Edges ?? []).Select(x => new GraphEdge
            {
                From = x.From,
                Branch = x.Branch,
                To = x.To,
                ExtensionData = ToModel(x.ExtensionData),
            })],
            ExtensionData = ToModel(graph.ExtensionData),
        };
    }

    private static VariableFile ToFile(VariableDefinition variable) => new()
    {
        Name = variable.Name,
        Type = variable.Type,
        Default = variable.Default,
        Description = variable.Description,
        ExtensionData = ToExtension(variable.ExtensionData),
    };

    private static VariableDefinition ToModel(VariableFile variable) => new()
    {
        Name = variable.Name,
        Type = variable.Type,
        Default = variable.Default,
        Description = variable.Description,
        ExtensionData = ToModel(variable.ExtensionData),
    };

    private static SortedDictionary<string, JsonElement> ToFile(ImmutableSortedDictionary<string, JsonElement> map)
        => new(map, StringComparer.Ordinal);

    // Null when empty so no property is written; Dictionary keeps the (sorted) insertion order.
    private static Dictionary<string, JsonElement>? ToExtension(ImmutableSortedDictionary<string, JsonElement> map)
        => map.IsEmpty ? null : new Dictionary<string, JsonElement>(map, StringComparer.Ordinal);

    private static ImmutableSortedDictionary<string, JsonElement> ToModel(IDictionary<string, JsonElement>? map)
        => map is null || map.Count == 0
            ? ImmutableSortedDictionary.Create<string, JsonElement>(StringComparer.Ordinal)
            : map.ToImmutableSortedDictionary(StringComparer.Ordinal);
}
