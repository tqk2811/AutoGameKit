using System.Text.Json;
using AutoGameKit.Editor.Agents;
using AutoGameKit.Editor.Helpers;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Settings.Enums;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Validation.Helpers;

namespace AutoGameKit.Editor.Tests;

public sealed class SettingsAndParameterTests
{
    [Theory]
    [InlineData(ParameterKind.Integer, "42", "42")]
    [InlineData(ParameterKind.Duration, "1500", "1500")]
    [InlineData(ParameterKind.Number, "0.75", "0.75")]
    [InlineData(ParameterKind.Boolean, "true", "true")]
    [InlineData(ParameterKind.String, "hello", "hello")]
    [InlineData(ParameterKind.Point, "10, 20", "10,20")]
    [InlineData(ParameterKind.Region, "1,2,30,40", "1,2,30,40")]
    public void ParameterText_RoundTrips_AndFitsTheValidator(ParameterKind kind, string text, string shown)
    {
        Assert.True(ParameterText.TryParse(kind, text, out JsonElement? value, out string? error), error);
        Assert.Null(ParameterValues.Check(kind, value!.Value));
        Assert.Equal(shown, ParameterText.Format(kind, value));
    }

    [Theory]
    [InlineData(ParameterKind.Integer, "1.5")]
    [InlineData(ParameterKind.Number, "abc")]
    [InlineData(ParameterKind.Point, "1")]
    [InlineData(ParameterKind.Boolean, "yes")]
    public void ParameterText_RejectsBadText(ParameterKind kind, string text)
    {
        Assert.False(ParameterText.TryParse(kind, text, out _, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ParameterText_EmptyMeansNotSet()
    {
        Assert.True(ParameterText.TryParse(ParameterKind.Integer, "  ", out JsonElement? value, out _));
        Assert.Null(value);
    }

    [Fact]
    public void Settings_McpOutsideLocalhost_NeedsKey()
    {
        SettingsViewModel settings = new(new EditorSettings()) { McpAddress = "0.0.0.0" };
        Assert.Null(settings.TryBuild());
        Assert.NotNull(settings.Error);

        settings.McpApiKey = "k";
        EditorSettings built = Assert.IsType<EditorSettings>(settings.TryBuild());
        Assert.Equal("k", SecretProtector.Unprotect(built.McpApiKeyProtected));
        Assert.DoesNotContain("\"k\"", built.McpApiKeyProtected);
    }

    [Fact]
    public void Settings_ApiKey_IsStoredEncryptedAndKeptWhenLeftEmpty()
    {
        SettingsViewModel first = new(new EditorSettings()) { AiMode = AiMode.ClaudeApi };
        Assert.Null(first.TryBuild());
        first.ApiKey = "sk-test";
        EditorSettings saved = first.TryBuild()!;
        Assert.NotEqual("sk-test", saved.ClaudeApiKeyProtected);
        Assert.True(AgentHandlerFactory.IsConfigured(saved));

        SettingsViewModel second = new(saved);
        Assert.True(second.HasStoredApiKey);
        Assert.Equal(saved.ClaudeApiKeyProtected, second.TryBuild()!.ClaudeApiKeyProtected);

        second.RemoveApiKey = true;
        second.AiMode = AiMode.None;
        EditorSettings cleared = second.TryBuild()!;
        Assert.Null(cleared.ClaudeApiKeyProtected);
        Assert.False(AgentHandlerFactory.IsConfigured(cleared));
    }

    [Fact]
    public void SettingsStore_RoundTrips()
    {
        string path = Path.Combine(Path.GetTempPath(), "AutoGameKit.Editor.Tests", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            EditorSettingsStore store = new(path);
            Assert.Equal(new EditorSettings(), store.Load());
            store.Save(new EditorSettings { AiMode = AiMode.ClaudeCli, McpPort = 6000 });
            EditorSettings loaded = store.Load();
            Assert.Equal(AiMode.ClaudeCli, loaded.AiMode);
            Assert.Equal(6000, loaded.McpPort);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
