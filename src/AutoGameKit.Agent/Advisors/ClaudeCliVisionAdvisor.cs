using System.ComponentModel;
using System.Text.Json;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Processes;

namespace AutoGameKit.Agent.Advisors;

public sealed record ClaudeCliOptions
{
    /// <summary>Claude Code executable (installed and logged in). On Windows the native installer puts <c>claude.exe</c> on PATH; an npm install needs the full path of <c>claude.cmd</c>.</summary>
    public string ExecutablePath { get; init; } = "claude";

    /// <summary><c>--model</c>; null = Claude Code default.</summary>
    public string? Model { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Parent of the per-call temp folder; null = %TEMP%\AutoGameKit.Agent.</summary>
    public string? TempRoot { get; init; }
}

/// <summary>
/// Asks Claude Code in print mode. Runs
/// <c>claude -p --output-format json --allowedTools Read --add-dir &lt;tmp&gt; [--model M]</c> in the temp folder,
/// prompt on stdin (it names the PNG path, which the Read tool opens), and parses the <c>result</c> field of the JSON envelope.
/// Meant for a developer machine (Plan 4: a personal subscription is not for 24/7 bots).
/// </summary>
public sealed class ClaudeCliVisionAdvisor : IVisionAdvisor
{
    private readonly IProcessRunner _runner;
    private readonly ClaudeCliOptions _options;

    public ClaudeCliVisionAdvisor(IProcessRunner runner, ClaudeCliOptions? options = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _options = options ?? new ClaudeCliOptions();
    }

    public string Name => "claude-cli";

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var folder = new TempImageFolder(_options.TempRoot, request.ImagePng);

        List<string> arguments = ["-p", "--output-format", "json", "--allowedTools", "Read", "--add-dir", folder.Directory];
        if (_options.Model is not null)
            arguments.AddRange(["--model", _options.Model]);

        string prompt = AdvicePrompt.SystemPrompt + "\n\n" + AdvicePrompt.BuildUserText(request, folder.ImagePath)
            + "\nRead the screenshot file with the Read tool first. Do not use any other tool.";

        ProcessResult result;
        try
        {
            result = await _runner.RunAsync(
                new ProcessSpec { FileName = _options.ExecutablePath, Arguments = arguments, StandardInput = prompt, WorkingDirectory = folder.Directory, Timeout = _options.Timeout },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception ex)
        {
            return VisionAdvice.Failed(Name, $"Could not start '{_options.ExecutablePath}': {ex.Message}");
        }

        return ParseOutput(result, request.Context);
    }

    internal VisionAdvice ParseOutput(ProcessResult result, SituationContext context)
    {
        if (result.TimedOut)
            return VisionAdvice.Failed(Name, $"claude did not finish within {_options.Timeout.TotalSeconds:0} s.");

        string? envelope = AdviceResponseParser.ExtractJsonObject(result.StandardOutput);
        if (envelope is null)
            return VisionAdvice.Failed(Name, $"claude exited with {result.ExitCode} without JSON output: {Tail(result.StandardError)}");

        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope);
            JsonElement root = document.RootElement;
            bool isError = root.TryGetProperty("is_error", out JsonElement error) && error.ValueKind == JsonValueKind.True;
            string? text = root.TryGetProperty("result", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (isError || result.ExitCode != 0)
                return VisionAdvice.Failed(Name, $"claude reported an error (exit {result.ExitCode}): {Tail(text ?? result.StandardError)}");
            return AdviceResponseParser.Parse(Name, text, context);
        }
        catch (JsonException ex)
        {
            return VisionAdvice.Failed(Name, "claude output is not JSON: " + ex.Message);
        }
    }

    private static string Tail(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : text.Length <= 500 ? text.Trim() : "..." + text[^500..].Trim();
}
