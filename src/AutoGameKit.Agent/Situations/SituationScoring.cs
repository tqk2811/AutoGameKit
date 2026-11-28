using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Situations;

/// <summary>
/// Scoring rules shared by every store: reliability from replay results (Laplace-smoothed success rate, so a
/// new pattern starts at 0.5) and retirement of patterns that fail too often (Plan 4: "loại mẫu thất bại nhiều").
/// </summary>
public sealed class SituationScoring
{
    private readonly int _minFailuresToRetire;
    private readonly double _retireBelowReliability;
    private readonly TimeProvider _timeProvider;

    /// <param name="minFailuresToRetire">A pattern is never retired before failing this many times.</param>
    /// <param name="retireBelowReliability">Retired once its reliability falls below this value (and the failure minimum is reached).</param>
    public SituationScoring(int minFailuresToRetire = 3, double retireBelowReliability = 0.34, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minFailuresToRetire, 1);
        _minFailuresToRetire = minFailuresToRetire;
        _retireBelowReliability = retireBelowReliability;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>(success + 1) / (success + failure + 2).</summary>
    public static double Reliability(SituationRecord record)
        => (record.SuccessCount + 1.0) / (record.SuccessCount + record.FailureCount + 2.0);

    public static double RankScore(SituationRecord record, float similarity) => similarity * Reliability(record);

    /// <summary>The record after one more replay result; a failing Pending/Approved pattern may become Retired.</summary>
    public SituationRecord ApplyOutcome(SituationRecord record, bool succeeded)
    {
        var updated = record with
        {
            SuccessCount = record.SuccessCount + (succeeded ? 1 : 0),
            FailureCount = record.FailureCount + (succeeded ? 0 : 1),
            LastOutcomeSucceeded = succeeded,
            UpdatedAt = _timeProvider.GetUtcNow(),
        };

        bool replayable = updated.Status is SituationStatus.Pending or SituationStatus.Approved;
        if (replayable && updated.FailureCount >= _minFailuresToRetire && Reliability(updated) < _retireBelowReliability)
            updated = updated with { Status = SituationStatus.Retired };
        return updated;
    }

    public static bool IsReplayable(SituationStatus status, bool includePending)
        => status == SituationStatus.Approved || (includePending && status == SituationStatus.Pending);
}
