namespace AutoGameKit.Agent.Advisors;

/// <summary>Claude Messages API settings. <see cref="ApiKey"/> is never logged nor shown by <see cref="ToString"/>.</summary>
public sealed record ClaudeApiOptions
{
    public const string DefaultModel = "claude-sonnet-5-5";

    public required string ApiKey { get; init; }

    public string Model { get; init; } = DefaultModel;

    public Uri BaseAddress { get; init; } = new("https://api.anthropic.com/");

    /// <summary>Value of the <c>anthropic-version</c> header.</summary>
    public string ApiVersion { get; init; } = "2026-10-21";

    public int MaxTokens { get; init; } = 4096;

    /// <summary><c>output_config.effort</c> (low/medium/high/xhigh/max); null = model default.</summary>
    public string? Effort { get; init; } = "medium";

    /// <summary>
    /// Server-side fallback when a safety classifier declines (<c>fallbacks: "default"</c> + beta header
    /// <c>server-side-fallback-2026-07-01</c>). Turn off on platforms or proxies that reject it.
    /// </summary>
    public bool UseServerSideFallback { get; init; } = true;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    public override string ToString() => $"ClaudeApiOptions {{ Model = {Model}, BaseAddress = {BaseAddress}, ApiVersion = {ApiVersion}, ApiKey = *** }}";
}
