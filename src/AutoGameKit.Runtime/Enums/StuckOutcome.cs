namespace AutoGameKit.Runtime.Enums;

/// <summary>What became of a stuck resolution the session applied (see <see cref="Interfaces.IStuckOutcomeObserver"/>).</summary>
public enum StuckOutcome
{
    /// <summary>The resolution could not be applied: its replay failed on a live device, or it pointed nowhere.</summary>
    ReplayFailed,

    /// <summary>
    /// The session got past the stuck: real progress (a module return, <see cref="CommandContext.ReportProgress"/>),
    /// a module left by <see cref="StuckResolutionKind.ExitModule"/>, or the node the resolution led to left on a connected
    /// branch that is not a stuck one, before any new stuck. For an endless loop or no progress
    /// (<see cref="StuckReason.RepeatedState"/>, <see cref="StuckReason.NoProgress"/>) that last test is not enough: a
    /// screen different from the stuck one, or <see cref="RunOptions.StuckEscapeSteps"/> steps without a new stuck, is needed.
    /// </summary>
    Escaped,

    /// <summary>
    /// The session got stuck again at the same node (or at the node the resolution led to) before escaping; for an
    /// endless loop or no progress, any new loop or no progress before the escape is confirmed, wherever it is reported.
    /// </summary>
    StuckAgain,

    /// <summary>Not known: the session ended, was stopped or lost its device, or got stuck elsewhere first.</summary>
    Unknown,
}
