using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Interfaces;

/// <summary>
/// The situation store (RAG) of Plan 4. Behind an interface so a future kit server can replace the direct
/// Qdrant access without touching callers (Plan 8). Implementations must be thread-safe.
/// </summary>
public interface ISituationStore
{
    /// <summary>Inserts or replaces a situation (by <see cref="SituationRecord.Id"/>).</summary>
    Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default);

    Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Similar replayable situations, best <see cref="SituationMatch.RankScore"/> first.</summary>
    Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the result of a replay: bumps the success/failure count and retires a pattern that keeps failing.
    /// Returns the updated record, or null when it no longer exists.
    /// </summary>
    Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default);

    /// <summary>Review in the Editor: approve, reject, or bring back a retired pattern.</summary>
    Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>All situations of a project (optionally one status), newest first, for review screens.</summary>
    Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default);
}
