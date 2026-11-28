using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoGameKit.Editor.Settings;

/// <summary>Loads and saves <see cref="EditorSettings"/> as JSON in one file.</summary>
public sealed class EditorSettingsStore
{
    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <param name="filePath">Null = %APPDATA%\AutoGameKit\Editor\settings.json.</param>
    public EditorSettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoGameKit", "Editor", "settings.json");
    }

    public string FilePath { get; }

    /// <summary>Defaults when the file is missing or unreadable.</summary>
    public EditorSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(FilePath), _json) ?? new EditorSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken settings file must not stop the Editor; it is rewritten on the next save.
        }
        return new EditorSettings();
    }

    public void Save(EditorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, _json));
        File.Move(temp, FilePath, overwrite: true);
    }
}
