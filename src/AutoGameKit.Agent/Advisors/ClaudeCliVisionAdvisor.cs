using System.ComponentModel;
using System.Text.Json;
using AutoGameKit.Agent.Actions;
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
/// Asks Claude Code in print mode, locked down to reading the screenshot (flags checked against
/// <c>claude --help</c> of Claude Code 2.1.332):
/// <list type="bullet">
/// <item><c>--safe-mode</c>: no CLAUDE.md, skills, plugins, hooks, MCP servers, custom agents of the user (auth and model still work).</item>
/// <item><c>--strict-mcp-config</c> without <c>--mcp-config</c>: no MCP server at all.</item>
/// <item><c>--tools Read</c> + <c>--allowedTools Read</c>: Read is the only built-in tool, pre-approved;
/// <c>--disallowedTools Bash,Write,Edit,WebFetch,WebSearch</c> as a second fence; <c>--permission-mode dontAsk</c> denies any other prompt.</item>
/// <item><c>--no-session-persistence</c>: the throw-away session is not saved.</item>
/// </list>
/// Runs in the temp folder (<c>--add-dir</c> it), prompt on stdin (it names the PNG path, which the Read tool opens),
/// and parses the <c>result</c> field of the JSON envelope (<c>--output-format json</c>).
/// Meant for a developer machine (Plan 4: a personal subscription is not for 24/7 bots).
/// </summary>
public sealed class ClaudeCliVisionAdvisor : IVisionAdvisor
{
    private readonly IProcessRunner _runner;
    private readonly ClaudeCliOptions _options;
    private readonly AgentActionSanitizer _sanitizer;

    /// <param name="sanitizer">Null = <see cref="AgentActionSanitizer.Default"/>.</param>
    public ClaudeCliVisionAdvisor(IProcessRunner runner, ClaudeCliOptions? options = null, AgentActionSanitizer? sanitizer = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _options = options ?? new ClaudeCliOptions();
        _sanitizer = sanitizer ?? AgentActionSanitizer.Default;
    }

    public string Name => "claude-cli";

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var folder = new TempImageFolder(_options.TempRoot, request.ImagePng);

        List<string> arguments =
        [
            "-p", "--output-format", "json",
            "--safe-mode", "--strict-mcp-config", "--no-session-persistence",
            "--tools", "Read", "--allowedTools", "Read",
            "--disallowedTools", "Bash,Write,Edit,WebFetch,WebSearch",
            "--permission-mode", "dontAsk",
            "--add-dir", folder.Directory,
        ];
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
            return VisionAdvice.Failed(Name, $"Could not start '{_options.ExecutablePath}': {ex.Message}", reachedModel: false);
        }

        return ParseOutput(result, request);
    }

    internal VisionAdvice ParseOutput(ProcessResult result, VisionAdviceRequest request)
    {
        if (result.TimedOut)
            return VisionAdvice.Failed(Name, $"claude did not finish within {_options.Timeout.TotalSeconds:0} s.", reachedModel: true);

        string? envelope = AdviceResponseParser.ExtractJsonObject(result.StandardOutput);
        if (envelope is null)
            return VisionAdvice.Failed(Name, $"claude exited with {result.ExitCode} without JSON output: {Tail(result.StandardError)}", reachedModel: true);

        try
        {
            using JsonDocument document = JsonDocument.Parse(envelope);
            JsonElement root = document.RootElement;
            bool isError = root.TryGetProperty("is_error", out JsonElement error) && error.ValueKind == JsonValueKind.True;
            string? text = root.TryGetProperty("result", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (isError || result.ExitCode != 0)
                return VisionAdvice.Failed(Name, $"claude reported an error (exit {result.ExitCode}): {Tail(text ?? result.StandardError)}", reachedModel: true);
            return AdviceResponseParser.Parse(Name, text, request, _sanitizer);
        }
        catch (JsonException ex)
        {
            return VisionAdvice.Failed(Name, "claude output is not JSON: " + ex.Message, reachedModel: true);
        }
    }

    private static string Tail(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : text.Length <= 500 ? text.Trim() : "..." + text[^500..].Trim();
}
