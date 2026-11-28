namespace AutoGameKit.Agent.Models;

/// <summary>Bounds applied by <c>AgentActionSanitizer</c> to every action list (advisor answers and stored patterns).</summary>
public sealed record AgentActionLimits
{
    /// <summary>Actions past this count are dropped.</summary>
    public int MaxActions { get; init; } = 10;

    /// <summary>Total of all <c>Wait</c> durations; a wait that would go past it is shortened, later waits dropped.</summary>
    public TimeSpan MaxTotalWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Longest swipe duration.</summary>
    public TimeSpan MaxSwipeDuration { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>A <c>Text</c> action longer than this is dropped (cutting it would type something else).</summary>
    public int MaxTextLength { get; init; } = 100;

    /// <summary>Explanations are cut to this length before being stored or shown.</summary>
    public int MaxExplanationLength { get; init; } = 1000;
}
