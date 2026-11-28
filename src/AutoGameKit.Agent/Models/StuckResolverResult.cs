using AutoGameKit.Agent.Enums;

namespace AutoGameKit.Agent.Models;

public sealed record StuckResolverResult
{
    public required StuckResolutionKind Kind { get; init; }

    /// <summary>Actions to replay (normalised coordinates); empty unless <see cref="StuckResolutionKind.ReplayPattern"/> or <see cref="StuckResolutionKind.NewAdvice"/>.</summary>
    public IReadOnlyList<AgentAction> Actions { get; init; } = [];

    /// <summary>Pattern to report the replay outcome for (<c>StuckResolver.ReportOutcomeAsync</c>).</summary>
    public Guid? SituationId { get; init; }

    /// <summary>Context the replayed pattern was saved with (<see cref="StuckResolutionKind.ReplayPattern"/> only).</summary>
    public SituationContext? PatternContext { get; init; }

    /// <summary>Similarity of the replayed pattern.</summary>
    public float? Similarity { get; init; }

    public string? Explanation { get; init; }

    /// <summary>Who produced the actions: <c>rag</c> or the advisor name.</summary>
    public string? Source { get; init; }

    /// <summary>
    /// True when the vision advisor was asked and its request reached the model (<see cref="VisionAdvice.ReachedModel"/>):
    /// the AI call happened and must stay counted. False for a stored pattern, no advisor, a spent quota, or an
    /// <see cref="StuckResolutionKind.AdvisorFailed"/> that never reached the model.
    /// </summary>
    public bool ReachedModel { get; init; }

    /// <summary>For <see cref="StuckResolutionKind.QuotaExceeded"/>: when the next AI call is allowed.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>True when the run can continue by replaying <see cref="Actions"/>.</summary>
    public bool HasActions => Kind is StuckResolutionKind.ReplayPattern or StuckResolutionKind.NewAdvice;
}
