using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Storage;

/// <summary>
/// JSON format of <c>project.json</c> and <c>modules/*.json</c>: camelCase, 2-space indent, LF line
/// ends, enums as camelCase strings, null properties omitted, non-ASCII text kept readable, so the
/// files diff well in git. Property order is the declaration order of the model classes;
/// dictionaries are sorted by key.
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

    public static string SerializeProject(ProjectModel project) => Serialize(project);

    public static string SerializeModule(ModuleModel module) => Serialize(module);

    /// <summary>Reads <c>project.json</c>. <see cref="ProjectModel.Modules"/> stays empty.</summary>
    public static ProjectModel DeserializeProject(string json, string? filePath = null)
        => Deserialize<ProjectModel>(json, ProjectModel.CurrentSchemaVersion, filePath);

    public static ModuleModel DeserializeModule(string json, string? filePath = null)
        => Deserialize<ModuleModel>(json, ModuleModel.CurrentSchemaVersion, filePath);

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
}
