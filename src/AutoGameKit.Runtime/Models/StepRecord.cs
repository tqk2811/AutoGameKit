namespace AutoGameKit.Runtime.Models;

/// <summary>One executed step of a session, as kept in <see cref="RunHistory"/>.</summary>
public sealed record StepRecord
{
    /// <summary>1-based number of the step in its session.</summary>
    public required long Sequence { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required TimeSpan Duration { get; init; }

    /// <summary>Module the node belongs to; null for the project graph.</summary>
    public string? Module { get; init; }

    public required string NodeId { get; init; }

    public required string NodeType { get; init; }

    /// <summary>Branch the command returned; null when it threw.</summary>
    public string? Branch { get; init; }

    /// <summary>Error message when the command threw or timed out.</summary>
    public string? Error { get; init; }

    /// <summary>Set when the step ended stuck: the reason and what was done about it.</summary>
    public string? Stuck { get; init; }

    /// <summary>Signature of the last screen captured up to this step (see <see cref="Helpers.ScreenSignature"/>).</summary>
    public ulong? ScreenHash { get; init; }

    public override string ToString() => $"#{Sequence} {Module ?? "<project>"}/{NodeId} ({NodeType}) -> {Branch ?? Error}";
}
