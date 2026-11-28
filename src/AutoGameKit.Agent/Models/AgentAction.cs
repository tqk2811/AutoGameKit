using AutoGameKit.Agent.Enums;

namespace AutoGameKit.Agent.Models;

/// <summary>
/// One recovery step. Coordinates are NORMALISED to the screenshot (0..1 on each axis) so a pattern learned
/// at one resolution replays on another; Runtime multiplies by the device size.
/// </summary>
public sealed record AgentAction
{
    public required AgentActionKind Kind { get; init; }

    /// <summary>Tap point or swipe start, 0..1.</summary>
    public double? X { get; init; }

    public double? Y { get; init; }

    /// <summary>Swipe end, 0..1.</summary>
    public double? X2 { get; init; }

    public double? Y2 { get; init; }

    /// <summary>Wait length or swipe duration.</summary>
    public int? DurationMs { get; init; }

    /// <summary>Key name for <see cref="AgentActionKind.Key"/> (e.g. <c>Enter</c>, <c>Escape</c>).</summary>
    public string? Key { get; init; }

    /// <summary>Text for <see cref="AgentActionKind.Text"/>.</summary>
    public string? Text { get; init; }

    /// <summary>Target node for <see cref="AgentActionKind.JumpToNode"/>.</summary>
    public string? NodeId { get; init; }
}
