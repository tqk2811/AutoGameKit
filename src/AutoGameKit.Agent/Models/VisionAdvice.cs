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

    public static VisionAdvice Failed(string advisorName, string reason)
        => new() { Status = VisionAdviceStatus.Failed, AdvisorName = advisorName, Explanation = reason };
}
