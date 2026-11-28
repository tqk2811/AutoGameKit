namespace AutoGameKit.Runtime.Enums;

public enum StuckReason
{
    /// <summary>The command returned a branch that has no edge (typically <c>timeout</c> or <c>stuck</c>).</summary>
    UnconnectedBranch,

    /// <summary>The same node ran too many times in a row on the same screen.</summary>
    RepeatedState,

    /// <summary>No new node or screen for longer than the configured time.</summary>
    NoProgress,

    /// <summary>The command threw and has no connected <c>failure</c> branch.</summary>
    CommandError,

    /// <summary>The command ran past the step timeout and has no connected <c>timeout</c> branch.</summary>
    StepTimeout,

    /// <summary>A module without entry node was entered, or module calls nest too deep.</summary>
    InvalidFlow,
}
