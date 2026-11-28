namespace AutoGameKit.Editor.Settings.Enums;

/// <summary>Which AI the stuck handler asks after the situation store found nothing.</summary>
public enum AiMode
{
    /// <summary>No AI: the default stuck handler of Runtime.</summary>
    None,

    /// <summary>Claude API with an API key (recommended for bots, Plan 4).</summary>
    ClaudeApi,

    /// <summary>Claude Code CLI installed and logged in (developer machine).</summary>
    ClaudeCli,

    /// <summary>Codex CLI installed and logged in (developer machine).</summary>
    CodexCli,
}
