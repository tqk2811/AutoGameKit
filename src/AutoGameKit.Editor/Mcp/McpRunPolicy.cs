using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;

namespace AutoGameKit.Editor.Mcp;

/// <summary>
/// Which devices MCP may start a test run on: only the device selected in the Editor
/// (<see cref="RunController.SelectedDeviceKey"/>) or one the user listed in the settings, and only while
/// <see cref="EditorSettings.McpRunEnabled"/> is on. An agent must never drive an arbitrary device or window.
/// </summary>
public sealed class McpRunPolicy(Func<EditorSettings> settings, RunController runs)
{
    private static readonly char[] _separators = [';', ',', '\r', '\n'];

    /// <summary>Null when MCP may run on <paramref name="deviceKey"/>; otherwise the reason it may not.</summary>
    public string? Deny(string deviceKey)
    {
        EditorSettings current = settings();
        if (!current.McpRunEnabled)
            return "Test runs from MCP are turned off in the Editor settings.";
        if (IsAllowed(current, deviceKey))
            return null;
        return $"Device '{deviceKey}' is not allowed for MCP runs: select it in the Editor, or add it to the MCP allowed devices in the settings.";
    }

    public bool IsAllowed(string deviceKey) => IsAllowed(settings(), deviceKey);

    public static IReadOnlyList<string> ParseAllowed(string? text)
        => string.IsNullOrWhiteSpace(text) ? [] : text.Split(_separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private bool IsAllowed(EditorSettings current, string deviceKey)
        => current.McpRunEnabled
            && (string.Equals(runs.SelectedDeviceKey, deviceKey, StringComparison.Ordinal)
                || ParseAllowed(current.McpRunAllowedDevices).Contains(deviceKey, StringComparer.Ordinal));
}
