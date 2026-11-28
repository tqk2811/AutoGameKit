namespace AutoGameKit.Runtime;

/// <summary>Limits and stuck detection settings of a session.</summary>
public sealed record RunOptions
{
    /// <summary>Longest a single command may run; past it the step takes its <c>timeout</c> branch or is stuck. Null = no limit.</summary>
    public TimeSpan? StepTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Same node run this many times in a row on the same screen means stuck (Plan section 4, "lặp vô hạn").
    /// 0 disables the check.
    /// </summary>
    public int MaxRepeatsOnSameScreen { get; init; } = 100;

    /// <summary>No new node and no new screen for this long means stuck. Null disables the check.</summary>
    public TimeSpan? NoProgressTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The stuck handler is asked at most this many times in a row for the same node, then the stuck is unresolved.</summary>
    public int MaxStuckAttemptsPerNode { get; init; } = 3;

    /// <summary>Steps kept in <see cref="RunSession.History"/>.</summary>
    public int HistoryCapacity { get; init; } = 1000;

    /// <summary>Steps handed to the stuck handler in <see cref="Models.StuckContext.RecentSteps"/>.</summary>
    public int StuckContextSteps { get; init; } = 20;

    /// <summary>Deepest module call nesting; deeper is stuck (<see cref="Enums.StuckReason.InvalidFlow"/>), catching runaway recursion.</summary>
    public int MaxCallDepth { get; init; } = 32;

    public static RunOptions Default { get; } = new();
}
