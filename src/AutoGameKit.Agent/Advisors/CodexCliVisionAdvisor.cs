using System.ComponentModel;
using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Processes;

namespace AutoGameKit.Agent.Advisors;

public sealed record CodexCliOptions
{
    /// <summary>Codex CLI executable (installed and logged in); an npm install on Windows needs the full path of <c>codex.cmd</c>.</summary>
    public string ExecutablePath { get; init; } = "codex";

    /// <summary><c>-m</c>; null = Codex default.</summary>
    public string? Model { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);

    public string? TempRoot { get; init; }
}

/// <summary>
/// Asks OpenAI Codex CLI non-interactively:
/// <c>codex exec --skip-git-repo-check --sandbox read-only --image &lt;png&gt; --output-last-message &lt;file&gt; [-m M] -</c>,
/// prompt on stdin (<c>-</c>), answer read from the last-message file (stdout as fallback).
/// <para>
/// NOT verified on a real Codex install (codex was still not on PATH when this was re-checked): flags follow the Codex CLI
/// documentation of <c>codex exec</c> (<c>-i/--image</c>, <c>-o/--output-last-message</c>, <c>-s/--sandbox</c>,
/// <c>--skip-git-repo-check</c>, prompt <c>-</c> = stdin). Check <c>codex exec --help</c> before relying on it.
/// </para>
/// </summary>
public sealed class CodexCliVisionAdvisor : IVisionAdvisor
{
    private readonly IProcessRunner _runner;
    private readonly CodexCliOptions _options;
    private readonly AgentActionSanitizer _sanitizer;

    /// <param name="sanitizer">Null = <see cref="AgentActionSanitizer.Default"/>.</param>
    public CodexCliVisionAdvisor(IProcessRunner runner, CodexCliOptions? options = null, AgentActionSanitizer? sanitizer = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _options = options ?? new CodexCliOptions();
        _sanitizer = sanitizer ?? AgentActionSanitizer.Default;
    }

    public string Name => "codex-cli";

    public async Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var folder = new TempImageFolder(_options.TempRoot, request.ImagePng);
        string lastMessagePath = Path.Combine(folder.Directory, "last-message.txt");

        List<string> arguments =
        [
            "exec", "--skip-git-repo-check", "--sandbox", "read-only",
            "--image", folder.ImagePath,
            "--output-last-message", lastMessagePath,
        ];
        if (_options.Model is not null)
            arguments.AddRange(["-m", _options.Model]);
        arguments.Add("-");

        string prompt = AdvicePrompt.SystemPrompt + "\n\n" + AdvicePrompt.BuildUserText(request)
            + "\nThe screenshot is the attached image. Do not run commands or edit files.";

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

        string? lastMessage = File.Exists(lastMessagePath) ? await File.ReadAllTextAsync(lastMessagePath, cancellationToken).ConfigureAwait(false) : null;
        return ParseOutput(result, lastMessage, request);
    }

    internal VisionAdvice ParseOutput(ProcessResult result, string? lastMessage, VisionAdviceRequest request)
    {
        if (result.TimedOut)
            return VisionAdvice.Failed(Name, $"codex did not finish within {_options.Timeout.TotalSeconds:0} s.", reachedModel: true);
        if (result.ExitCode != 0)
            return VisionAdvice.Failed(Name, $"codex exited with {result.ExitCode}: {Tail(result.StandardError)}", reachedModel: true);
        return AdviceResponseParser.Parse(Name, string.IsNullOrWhiteSpace(lastMessage) ? result.StandardOutput : lastMessage, request, _sanitizer);
    }

    private static string Tail(string text) => text.Length <= 500 ? text.Trim() : "..." + text[^500..].Trim();
}
