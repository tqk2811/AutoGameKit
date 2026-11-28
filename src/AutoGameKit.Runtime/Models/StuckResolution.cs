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

    /// <summary>Device actions run first (ignored for <see cref="StuckResolutionKind.Unresolved"/> and <see cref="StuckResolutionKind.Stop"/>).</summary>
    public IReadOnlyList<ReplayAction> Actions { get; init; } = [];

    /// <summary>Screen width the action points were taken on; null means the current screen (no rescaling).</summary>
    public int? ScreenWidth { get; init; }

    /// <summary>Screen height the action points were taken on; null means the current screen.</summary>
    public int? ScreenHeight { get; init; }

    /// <summary>
    /// <see cref="StuckResolutionKind.JumpTo"/>: module to enter; null stays in the current graph.
    /// Entering a module calls it from the stuck node: its result comes back on that node's branches.
    /// </summary>
    public string? Module { get; init; }

    /// <summary><see cref="StuckResolutionKind.JumpTo"/>: node to continue at; null = entry of <see cref="Module"/>.</summary>
    public string? NodeId { get; init; }

    /// <summary><see cref="StuckResolutionKind.ExitModule"/>: the result (output branch) the module returns.</summary>
    public string? Result { get; init; }

    /// <summary>Free text for logs and history (where the resolution came from, why).</summary>
    public string? Note { get; init; }

    public static StuckResolution Unresolved(string? note = null) => new() { Kind = StuckResolutionKind.Unresolved, Note = note };

    public static StuckResolution Stop(string? note = null) => new() { Kind = StuckResolutionKind.Stop, Note = note };

    public static StuckResolution Retry(IReadOnlyList<ReplayAction> actions, string? note = null)
        => new() { Kind = StuckResolutionKind.Retry, Actions = actions, Note = note };

    public static StuckResolution JumpTo(string? module, string? nodeId, IReadOnlyList<ReplayAction>? actions = null, string? note = null)
        => new() { Kind = StuckResolutionKind.JumpTo, Module = module, NodeId = nodeId, Actions = actions ?? [], Note = note };

    public static StuckResolution ExitModule(string result, IReadOnlyList<ReplayAction>? actions = null, string? note = null)
        => new() { Kind = StuckResolutionKind.ExitModule, Result = result, Actions = actions ?? [], Note = note };
}
