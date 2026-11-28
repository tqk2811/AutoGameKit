using AutoGameKit.Core.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;

namespace AutoGameKit.Runtime.Models;

/// <summary>
/// Everything known about a stuck session, handed to <see cref="IStuckHandler"/>: enough to search the
/// situation store (frame + module/node + recent steps) and to store a new situation with its resolution.
/// <para>Valid only during the handler call: <see cref="Frame"/> is disposed after it, clone it to keep it.</para>
/// </summary>
public sealed record StuckContext
{
    public required string SessionId { get; init; }

    public required string DeviceKey { get; init; }

    public required string ProjectName { get; init; }

    /// <summary>Folder of the running project on disk (<see cref="Graph.Compilation.CompiledProject.ProjectDirectory"/>); null when unknown.</summary>
    public string? ProjectDirectory { get; init; }

    /// <summary>Revision of the compiled project snapshot.</summary>
    public required long Revision { get; init; }

    public required StuckReason Reason { get; init; }

    public required string Message { get; init; }

    /// <summary>Module of the stuck node; null for the project graph.</summary>
    public string? Module { get; init; }

    public required string NodeId { get; init; }

    public required string NodeType { get; init; }

    /// <summary>Node ids of the stuck graph (module or project graph): the targets a <see cref="StuckResolution.JumpTo"/> with a null module may name.</summary>
    public IReadOnlyList<string> AvailableNodes { get; init; } = [];

    /// <summary>Branch returned by the node when the reason is an unconnected branch.</summary>
    public string? Branch { get; init; }

    /// <summary>Modules on the call stack, outermost first (the stuck module last).</summary>
    public required IReadOnlyList<string> CallStack { get; init; }

    /// <summary>Screen at the time of stuck (captured fresh); null when capturing failed.</summary>
    public Frame? Frame { get; init; }

    /// <summary>Last steps of the session, oldest first.</summary>
    public required IReadOnlyList<StepRecord> RecentSteps { get; init; }

    /// <summary>Copy of the variables visible at the stuck node (module locals over session globals).</summary>
    public required IReadOnlyDictionary<string, object?> Variables { get; init; }

    /// <summary>How many times this node got stuck in a row before this call (0 = first time).</summary>
    public int Attempt { get; init; }

    /// <summary>Hourly AI quota of this device: call <see cref="IAiCallBudget.TryAcquire"/> before calling a model.</summary>
    public required IAiCallBudget AiBudget { get; init; }
}
