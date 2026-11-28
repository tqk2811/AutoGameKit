using System.Net;
using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Settings.Enums;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>
/// The Settings dialog. Secrets typed here are never shown back: an empty box keeps the stored value,
/// the "remove" boxes clear it. Saved per user (<see cref="EditorSettingsStore"/>), never into a project.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly EditorSettings _original;

    [ObservableProperty]
    private AiMode _aiMode;

    [ObservableProperty]
    private string _apiKey = "";

    [ObservableProperty]
    private bool _removeApiKey;

    [ObservableProperty]
    private string _aiModel;

    [ObservableProperty]
    private string _cliExecutablePath;

    [ObservableProperty]
    private SituationStoreMode _situationStore;

    [ObservableProperty]
    private string _qdrantInstallDirectory;

    [ObservableProperty]
    private string _adbPath;

    [ObservableProperty]
    private bool _mcpEnabled;

    [ObservableProperty]
    private string _mcpAddress;

    [ObservableProperty]
    private string _mcpPort;

    [ObservableProperty]
    private string _mcpApiKey = "";

    [ObservableProperty]
    private bool _removeMcpApiKey;

    [ObservableProperty]
    private bool _mcpRunEnabled;

    [ObservableProperty]
    private string _mcpRunAllowedDevices;

    [ObservableProperty]
    private bool _mcpRunOutsideLocalhost;

    [ObservableProperty]
    private string? _error;

    public SettingsViewModel(EditorSettings settings)
    {
        _original = settings ?? throw new ArgumentNullException(nameof(settings));
        _aiMode = settings.AiMode;
        _aiModel = settings.AiModel ?? "";
        _cliExecutablePath = settings.CliExecutablePath ?? "";
        _situationStore = settings.SituationStore;
        _qdrantInstallDirectory = settings.QdrantInstallDirectory ?? "";
        _adbPath = settings.AdbPath ?? "";
        _mcpEnabled = settings.McpEnabled;
        _mcpAddress = settings.McpAddress;
        _mcpPort = settings.McpPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _mcpRunEnabled = settings.McpRunEnabled;
        _mcpRunAllowedDevices = settings.McpRunAllowedDevices ?? "";
        _mcpRunOutsideLocalhost = settings.McpRunOutsideLocalhost;
    }

    public static IReadOnlyList<AiMode> AiModes { get; } = Enum.GetValues<AiMode>();

    public static IReadOnlyList<SituationStoreMode> SituationStores { get; } = Enum.GetValues<SituationStoreMode>();

    public bool HasStoredApiKey => !string.IsNullOrEmpty(_original.ClaudeApiKeyProtected);

    public bool HasStoredMcpApiKey => !string.IsNullOrEmpty(_original.McpApiKeyProtected);

    /// <summary>The settings to save, or null with <see cref="Error"/> set.</summary>
    public EditorSettings? TryBuild()
    {
        Error = null;
        if (!int.TryParse(McpPort, out int port) || port is < 1 or > 65535)
        {
            Error = "MCP port must be 1..65535.";
            return null;
        }
        if (!IPAddress.TryParse(McpAddress.Trim(), out IPAddress? address) && McpAddress.Trim() != "localhost")
        {
            Error = "MCP address must be an IP address (127.0.0.1, 0.0.0.0...) or localhost.";
            return null;
        }
        string? apiKey = RemoveApiKey ? null
            : ApiKey.Length > 0 ? SecretProtector.Protect(ApiKey.Trim())
            : _original.ClaudeApiKeyProtected;
        string? mcpKey = RemoveMcpApiKey ? null
            : McpApiKey.Length > 0 ? SecretProtector.Protect(McpApiKey.Trim())
            : _original.McpApiKeyProtected;
        if (AiMode == AiMode.ClaudeApi && apiKey is null)
        {
            Error = "Claude API needs an API key.";
            return null;
        }
        if (McpEnabled && !McpServerHost.IsLoopback(McpAddress.Trim()) && mcpKey is null)
        {
            Error = "Listening outside localhost needs an MCP API key.";
            return null;
        }
        return _original with
        {
            AiMode = AiMode,
            ClaudeApiKeyProtected = apiKey,
            AiModel = Blank(AiModel),
            CliExecutablePath = Blank(CliExecutablePath),
            SituationStore = SituationStore,
            QdrantInstallDirectory = Blank(QdrantInstallDirectory),
            AdbPath = Blank(AdbPath),
            McpEnabled = McpEnabled,
            McpAddress = McpAddress.Trim(),
            McpPort = port,
            McpApiKeyProtected = mcpKey,
            McpRunEnabled = McpRunEnabled,
            McpRunAllowedDevices = McpRunPolicy.ParseAllowed(McpRunAllowedDevices) is { Count: > 0 } allowed ? string.Join(";", allowed) : null,
            McpRunOutsideLocalhost = McpRunOutsideLocalhost,
        };
    }

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
