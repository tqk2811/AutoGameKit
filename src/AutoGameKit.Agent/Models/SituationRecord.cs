using AutoGameKit.Agent.Enums;

namespace AutoGameKit.Agent.Models;

/// <summary>One stored situation: what the screen looked like and what got the run out of it (Plan 4).</summary>
public sealed record SituationRecord
{
    public required Guid Id { get; init; }

    /// <summary>L2-normalised image embedding (<c>IImageEmbedder</c>).</summary>
    public required float[] Embedding { get; init; }

    public required SituationContext Context { get; init; }

    /// <summary>Path of the saved screenshot/thumbnail (relative to the project when possible), optional.</summary>
    public string? ImageReference { get; init; }

    public required IReadOnlyList<AgentAction> Actions { get; init; }

    /// <summary>Why these actions (from the advisor or the user).</summary>
    public string? Explanation { get; init; }

    public required SituationSource Source { get; init; }

    public SituationStatus Status { get; init; } = SituationStatus.Pending;

    public int SuccessCount { get; init; }

    public int FailureCount { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Result of the most recent replay; null before the first one.</summary>
    public bool? LastOutcomeSucceeded { get; init; }
}
