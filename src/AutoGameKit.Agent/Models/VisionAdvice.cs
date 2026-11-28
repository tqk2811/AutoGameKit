using AutoGameKit.Agent.Enums;

namespace AutoGameKit.Agent.Models;

/// <summary>Answer of a vision advisor, already converted to normalised <see cref="AgentAction"/> coordinates.</summary>
public sealed record VisionAdvice
{
    public required VisionAdviceStatus Status { get; init; }

    public IReadOnlyList<AgentAction> Actions { get; init; } = [];

    /// <summary>Why (from the model), or the failure reason.</summary>
    public string? Explanation { get; init; }

    /// <summary>Which advisor answered (e.g. <c>claude-api:claude-sonnet-5-5</c>).</summary>
    public required string AdvisorName { get; init; }

    /// <summary>
    /// True when the request reached the model (it ran and may have been billed), even if the answer is unusable
    /// (refusal, cut answer, bad JSON, CLI error after running). False only when the model surely never ran
    /// (could not start the CLI, HTTP error, network failure): only then may the call be given back to the quota.
    /// </summary>
    public bool ReachedModel { get; init; } = true;

    /// <param name="reachedModel">See <see cref="ReachedModel"/>; pass true when unsure.</param>
    public static VisionAdvice Failed(string advisorName, string reason, bool reachedModel)
        => new() { Status = VisionAdviceStatus.Failed, AdvisorName = advisorName, Explanation = reason, ReachedModel = reachedModel };
}
