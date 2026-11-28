using AutoGameKit.Editor.Settings.Enums;

namespace AutoGameKit.Editor.Settings;

/// <summary>
/// Per-user Editor settings (%APPDATA%\AutoGameKit\Editor\settings.json). Never stored in a project folder;
/// secrets are kept encrypted with DPAPI for the current Windows user (<see cref="SecretProtector"/>).
/// </summary>
public sealed record EditorSettings
{
    public const int DefaultMcpPort = 5317;

    public AiMode AiMode { get; init; } = AiMode.None;

    /// <summary>Claude API key, DPAPI-protected (base64).</summary>
    public string? ClaudeApiKeyProtected { get; init; }

    /// <summary>Model for the API or the CLI; null = default.</summary>
    public string? AiModel { get; init; }

    /// <summary>CLI executable (claude / codex); null = found on PATH.</summary>
    public string? CliExecutablePath { get; init; }

    public SituationStoreMode SituationStore { get; init; } = SituationStoreMode.InMemory;

    /// <summary>Folder holding qdrant.exe (downloaded when missing); null = %LOCALAPPDATA%\AutoGameKit\qdrant.</summary>
    public string? QdrantInstallDirectory { get; init; }

    /// <summary>adb.exe; null = found on PATH.</summary>
    public string? AdbPath { get; init; }

    public bool McpEnabled { get; init; } = true;

    /// <summary>Address the MCP server listens on; only loopback is allowed without an API key.</summary>
    public string McpAddress { get; init; } = "127.0.0.1";

    public int McpPort { get; init; } = DefaultMcpPort;

    /// <summary>MCP API key, DPAPI-protected (base64); required when <see cref="McpAddress"/> is not loopback.</summary>
    public string? McpApiKeyProtected { get; init; }

    /// <summary>MCP may start test runs on the device selected in the Editor (and on <see cref="McpRunAllowedDevices"/>).</summary>
    public bool McpRunEnabled { get; init; } = true;

    /// <summary>Extra device keys MCP may run on even when not selected, separated by ';' or new lines; null = none.</summary>
    public string? McpRunAllowedDevices { get; init; }

    /// <summary>Offer the run tools when the MCP server listens outside localhost (off by default).</summary>
    public bool McpRunOutsideLocalhost { get; init; }

    public string? LastProjectDirectory { get; init; }
}
