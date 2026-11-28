using System.Collections.Concurrent;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;

namespace AutoGameKit.Agent.Situations;

/// <summary>
/// Store kept in memory (brute-force cosine search): for tests and for running without Qdrant.
/// Embeddings are expected L2-normalised, so cosine is a dot product.
/// </summary>
public sealed class InMemorySituationStore : ISituationStore
{
    private readonly ConcurrentDictionary<Guid, SituationRecord> _records = new();
    private readonly SituationScoring _scoring;
    private readonly Lock _updateLock = new();

    public InMemorySituationStore(SituationScoring? scoring = null) => _scoring = scoring ?? new SituationScoring();

    public Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        _records[record.Id] = record;
        return Task.CompletedTask;
    }

    public Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default)
        => Task.FromResult(_records.GetValueOrDefault(id));

    public Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        IReadOnlyList<SituationMatch> matches = _records.Values
            .Where(x => x.Context.ProjectId == query.ProjectId)
            .Where(x => query.ModuleId is null || x.Context.ModuleId == query.ModuleId)
            .Where(x => SituationScoring.IsReplayable(x.Status, query.IncludePending))
            .Where(x => x.Embedding.Length == query.Embedding.Length)
            .Select(x => (Record: x, Similarity: Dot(x.Embedding, query.Embedding)))
            .Where(x => x.Similarity >= query.MinSimilarity)
            .OrderByDescending(x => x.Similarity)
            .Take(query.TopK)
            .Select(x => new SituationMatch { Record = x.Record, Similarity = x.Similarity, RankScore = SituationScoring.RankScore(x.Record, x.Similarity) })
            .OrderByDescending(x => x.RankScore)
            .ToList();
        return Task.FromResult(matches);
    }

    public Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default)
    {
        lock (_updateLock)
        {
            if (!_records.TryGetValue(id, out SituationRecord? record))
                return Task.FromResult<SituationRecord?>(null);
            SituationRecord updated = _scoring.ApplyOutcome(record, succeeded);
            _records[id] = updated;
            return Task.FromResult<SituationRecord?>(updated);
        }
    }

    public Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default)
    {
        lock (_updateLock)
        {
            if (_records.TryGetValue(id, out SituationRecord? record))
                _records[id] = record with { Status = status, UpdatedAt = DateTimeOffset.UtcNow };
        }
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        _records.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SituationRecord> list = _records.Values
            .Where(x => x.Context.ProjectId == projectId && (status is null || x.Status == status))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    private static float Dot(float[] a, float[] b)
    {
        float sum = 0;
        for (int i = 0; i < a.Length; i++)
            sum += a[i] * b[i];
        return sum;
    }
}
