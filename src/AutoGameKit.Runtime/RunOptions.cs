namespace AutoGameKit.Runtime;

/// <summary>
/// Limits and stuck detection settings of a session. The stuck detection values are defaults: a project can
/// override them per project, module or node with its <c>stuckDetection</c> setting (see <see cref="Stuck.StuckDetectionSettings"/>).
/// </summary>
public sealed record RunOptions
{
    /// <summary>Longest a single command may run; past it the step takes its <c>timeout</c> branch or is stuck. Null = no limit.</summary>
    public TimeSpan? StepTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// A cycle of nodes (one node looping on itself, or a chain of up to <see cref="MaxCycleLength"/> nodes) repeated
    /// this many times in a row on the same screen, without progress, is stuck (<see cref="Enums.StuckReason.RepeatedState"/>).
    /// Pure computation nodes (data commands, <c>control.if</c>, <c>control.loop</c>) are not part of cycles.
    /// 0 disables the check; values below 2 count as 2.
    /// </summary>
    public int MaxCycleRepeats { get; init; } = 30;

    /// <summary>Longest node cycle the repeat detection looks for.</summary>
    public int MaxCycleLength { get; init; } = 16;

    /// <summary>
    /// Two screen signatures differing in at most this many of their 64 bits are the same screen (capture noise,
    /// a blinking cursor). A bigger difference resets the cycle detection.
    /// </summary>
    public int SameScreenMaxBits { get; init; } = 6;

    /// <summary>
    /// No progress for this long is stuck (<see cref="Enums.StuckReason.NoProgress"/>). Progress is a module return,
    /// <see cref="CommandContext.ReportProgress"/>, or a screen not seen since the last such event. Time spent in
    /// deliberate waits (<see cref="CommandContext.DelayAsync"/>: <c>control.wait</c>, polling of the wait commands)
    /// does not count. Null disables the check.
    /// </summary>
    public TimeSpan? NoProgressTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The stuck handler is asked at most this many times for the same node, then the stuck is unresolved.
    /// The count is reset only by real progress (a module return or <see cref="CommandContext.ReportProgress"/>),
    /// not by other nodes running in between.
    /// </summary>
    public int MaxStuckAttemptsPerNode { get; init; } = 3;

    /// <summary>
    /// The stuck handler is called at most this many times per <see cref="StuckHandlerCallWindow"/> in one session;
    /// one more stuck ends the session <see cref="Enums.SessionState.Stuck"/>. Catches a resolution that keeps
    /// "working" without ever getting the script anywhere. 0 disables the cap.
    /// </summary>
    public int MaxStuckHandlerCalls { get; init; } = 20;

    /// <summary>Sliding window of <see cref="MaxStuckHandlerCalls"/>.</summary>
    public TimeSpan StuckHandlerCallWindow { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Longest one <see cref="Interfaces.IStuckHandler.HandleAsync"/> call may take; past it the stuck is unresolved. Null = no limit.</summary>
    public TimeSpan? StuckHandlerTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Longest one <see cref="Interfaces.IStuckOutcomeObserver.OnOutcomeAsync"/> call may hold the session; past it the
    /// session moves on (the call is cancelled and abandoned). Zero or negative: the observer is never called.
    /// </summary>
    public TimeSpan StuckOutcomeTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A resolution of an endless loop or no progress (<see cref="Enums.StuckReason.RepeatedState"/>,
    /// <see cref="Enums.StuckReason.NoProgress"/>) counts as escaped only after real progress, a screen different from
    /// the stuck one, or this many steps without a new stuck; a new loop or no progress before that is
    /// <see cref="Enums.StuckOutcome.StuckAgain"/>, whichever node reports it. 0 or less = <see cref="MaxCycleLength"/>
    /// times <see cref="MaxCycleRepeats"/> (at least 2), long enough for the loop to be detected again.
    /// </summary>
    public int StuckEscapeSteps { get; init; }

    /// <summary>Steps kept in <see cref="RunSession.History"/>.</summary>
    public int HistoryCapacity { get; init; } = 1000;

    /// <summary>Steps handed to the stuck handler in <see cref="Models.StuckContext.RecentSteps"/>.</summary>
    public int StuckContextSteps { get; init; } = 20;

    /// <summary>Deepest module call nesting; deeper is stuck (<see cref="Enums.StuckReason.InvalidFlow"/>), catching runaway recursion.</summary>
    public int MaxCallDepth { get; init; } = 32;

    public static RunOptions Default { get; } = new();
}
