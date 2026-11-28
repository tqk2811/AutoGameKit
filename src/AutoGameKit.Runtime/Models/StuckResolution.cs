using System.Text.Json.Serialization;
using AutoGameKit.Runtime.Enums;

namespace AutoGameKit.Runtime.Models;

/// <summary>
/// What a session does after being stuck. Plain data (JSON-serializable) so the Agent can store a
/// resolution that worked next to the situation and return the same one next time.
/// </summary>
public sealed record StuckResolution
{
    [JsonConverter(typeof(JsonStringEnumConverter<StuckResolutionKind>))]
    public required StuckResolutionKind Kind { get; init; }

    /// <summary>Device actions run first, points normalized 0..1 (see <see cref="ReplayAction"/>; ignored for <see cref="StuckResolutionKind.Unresolved"/> and <see cref="StuckResolutionKind.Stop"/>).</summary>
    public IReadOnlyList<ReplayAction> Actions { get; init; } = [];

    /// <summary>
    /// <see cref="StuckResolutionKind.JumpTo"/>: module to switch to; null jumps to <see cref="NodeId"/> in the current graph.
    /// <para>
    /// Switching REPLACES the stuck module (tail call): its frame is dropped and the target module runs in its place,
    /// called by the same node that called the stuck module, so the target's result comes back on that caller's
    /// branches. In the project graph there is no module to replace: the target is then called from the stuck node,
    /// so its result comes back on that node's branches.
    /// </para>
    /// </summary>
    public string? Module { get; init; }

    /// <summary><see cref="StuckResolutionKind.JumpTo"/>: node to continue at; null = entry of <see cref="Module"/>.</summary>
    public string? NodeId { get; init; }

    /// <summary><see cref="StuckResolutionKind.ExitModule"/>: the result (output branch) the module returns.</summary>
    public string? Result { get; init; }

    /// <summary>Free text for logs and history (where the resolution came from, why).</summary>
    public string? Note { get; init; }

    /// <summary>
    /// The handler's own data, handed back untouched to <see cref="Interfaces.IStuckOutcomeObserver"/> (e.g. the id of the
    /// stored situation it replayed). Not serialized, not shown.
    /// </summary>
    [JsonIgnore]
    public object? Tag { get; init; }

    public static StuckResolution Unresolved(string? note = null) => new() { Kind = StuckResolutionKind.Unresolved, Note = note };

    public static StuckResolution Stop(string? note = null) => new() { Kind = StuckResolutionKind.Stop, Note = note };

    public static StuckResolution Retry(IReadOnlyList<ReplayAction> actions, string? note = null)
        => new() { Kind = StuckResolutionKind.Retry, Actions = actions, Note = note };

    public static StuckResolution JumpTo(string? module, string? nodeId, IReadOnlyList<ReplayAction>? actions = null, string? note = null)
        => new() { Kind = StuckResolutionKind.JumpTo, Module = module, NodeId = nodeId, Actions = actions ?? [], Note = note };

    public static StuckResolution ExitModule(string result, IReadOnlyList<ReplayAction>? actions = null, string? note = null)
        => new() { Kind = StuckResolutionKind.ExitModule, Result = result, Actions = actions ?? [], Note = note };
}
