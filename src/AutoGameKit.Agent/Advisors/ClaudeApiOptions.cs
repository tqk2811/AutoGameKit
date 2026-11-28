using Anthropic.Models.Beta.Messages;

namespace AutoGameKit.Agent.Advisors;

/// <summary>Claude Messages API settings (official <c>Anthropic</c> SDK). <see cref="ApiKey"/> is never logged nor shown by <see cref="ToString"/>.</summary>
public sealed record ClaudeApiOptions
{
    public const string DefaultModel = "claude-opus-5-5";

    public required string ApiKey { get; init; }

    public string Model { get; init; } = DefaultModel;

    /// <summary>API root; null = SDK default (<c>https://api.anthropic.com</c>).</summary>
    public Uri? BaseAddress { get; init; }

    public int MaxTokens { get; init; } = 4096;

    /// <summary><c>output_config.effort</c>, always sent (the model default could change under us).</summary>
    public Effort Effort { get; init; } = Effort.Medium;

    /// <summary>
    /// Server-side fallback when a safety classifier declines (<c>fallbacks: "default"</c> + beta
    /// <c>server-side-fallback-2026-07-01</c>). Turn off on platforms or proxies that reject it.
    /// </summary>
    public bool UseServerSideFallback { get; init; } = true;

    /// <summary>Whole call including SDK retries.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>SDK retries on 429/5xx/connection errors.</summary>
    public int MaxRetries { get; init; } = 2;

    public override string ToString() => $"ClaudeApiOptions {{ Model = {Model}, BaseAddress = {BaseAddress?.ToString() ?? "default"}, Effort = {Effort}, ApiKey = *** }}";
}
