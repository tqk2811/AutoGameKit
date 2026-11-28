namespace AutoGameKit.Runtime.Enums;

/// <summary>What became of a stuck resolution the session applied (see <see cref="Interfaces.IStuckOutcomeObserver"/>).</summary>
public enum StuckOutcome
{
    /// <summary>The resolution could not be applied: its replay failed on a live device, or it pointed nowhere.</summary>
    ReplayFailed,

    /// <summary>
    /// The session got past the stuck: real progress (a module return, <see cref="CommandContext.ReportProgress"/>),
    /// or the node the resolution led to left on a connected branch that is not a stuck one, before any new stuck.
    /// </summary>
    Escaped,

    /// <summary>The session got stuck again at the same node (or at the node the resolution led to) before escaping.</summary>
    StuckAgain,

    /// <summary>Not known: the session ended, was stopped or lost its device, or got stuck elsewhere first.</summary>
    Unknown,
}
