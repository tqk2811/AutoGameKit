using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Vision.Embedding.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Agent;

/// <summary>
/// Plan 4 flow once Runtime has detected a stuck run: embed the screen, look up the situation store, replay a
/// similar enough pattern; otherwise ask the vision advisor (within the device's AI quota), save its answer as a
/// new Pending pattern and return it. Runtime replays the actions and calls <see cref="ReportOutcomeAsync"/>, which
/// raises or lowers the pattern's score. Thread-safe as long as its dependencies are.
/// <para>
/// Every action list handed back (stored pattern or new advice) goes through <see cref="AgentActionSanitizer"/>
/// with the request's <see cref="StuckResolverRequest.AvailableNodes"/>; a pattern left with no action is skipped.
/// A Pending pattern replayed <see cref="StuckResolverOptions.MaxPendingReplays"/> times without review is skipped too.
/// A store failure never loses an advice already paid for: search errors count as "no pattern", a save error
/// returns the advice with a null <see cref="StuckResolverResult.SituationId"/>.
/// </para>
/// </summary>
public sealed class StuckResolver
{
    public const string RagSource = "rag";

    private readonly IImageEmbedder _embedder;
    private readonly ISituationStore _store;
    private readonly IAiQuota _quota;
    private readonly IVisionAdvisor? _advisor;
    private readonly StuckResolverOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly AgentActionSanitizer _sanitizer;

    /// <param name="advisor">Null = RAG only (no AI tier).</param>
    public StuckResolver(
        IImageEmbedder embedder,
        ISituationStore store,
        IAiQuota quota,
        IVisionAdvisor? advisor,
        StuckResolverOptions? options = null,
        ILogger<StuckResolver>? logger = null,
        TimeProvider? timeProvider = null,
        AgentActionSanitizer? sanitizer = null)
    {
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _quota = quota ?? throw new ArgumentNullException(nameof(quota));
        _advisor = advisor;
        _options = options ?? new StuckResolverOptions();
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sanitizer = sanitizer ?? AgentActionSanitizer.Default;
    }

    public async Task<StuckResolverResult> ResolveAsync(StuckResolverRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // CPU-bound ONNX inference: keep it off the caller's thread.
        float[] embedding = await Task.Run(() => _embedder.Embed(request.Image), cancellationToken).ConfigureAwait(false);

        IReadOnlyList<SituationMatch> matches = await SearchAsync(request, embedding, cancellationToken).ConfigureAwait(false);
        foreach (SituationMatch match in matches)
        {
            SituationRecord stored = match.Record;
            if (stored.Status == SituationStatus.Pending && stored.SuccessCount + stored.FailureCount >= _options.MaxPendingReplays)
            {
                _logger.LogDebug("Skipping pending situation {Id}: replayed {Count} times without review", stored.Id, stored.SuccessCount + stored.FailureCount);
                continue;
            }

            IReadOnlyList<AgentAction> actions = _sanitizer.Sanitize(stored.Actions, request.AvailableNodes);
            if (actions.Count == 0)
            {
                _logger.LogWarning("Skipping situation {Id}: no action left after sanitizing", stored.Id);
                continue;
            }

            _logger.LogInformation("Stuck on {Device}: replaying situation {Id} (similarity {Similarity:0.000})", request.DeviceId, stored.Id, match.Similarity);
            return new StuckResolverResult
            {
                Kind = StuckResolutionKind.ReplayPattern,
                Actions = actions,
                SituationId = stored.Id,
                PatternContext = stored.Context,
                Similarity = match.Similarity,
                Explanation = _sanitizer.TrimExplanation(stored.Explanation),
                Source = RagSource,
            };
        }

        if (_advisor is null)
            return new StuckResolverResult { Kind = StuckResolutionKind.NoAdvisor, Explanation = "No similar situation and no vision advisor configured." };

        if (!_quota.TryAcquire(request.DeviceId, out TimeSpan retryAfter))
        {
            _logger.LogWarning("Stuck on {Device}: AI quota spent, retry in {RetryAfter}", request.DeviceId, retryAfter);
            return new StuckResolverResult { Kind = StuckResolutionKind.QuotaExceeded, RetryAfter = retryAfter, Explanation = "AI call quota for this device is spent." };
        }

        VisionAdvice advice = await _advisor.AdviseAsync(new VisionAdviceRequest
        {
            ImagePng = request.ImagePng,
            Context = request.Context,
            Goal = request.Goal,
            RecentHistory = request.RecentHistory,
            AvailableNodes = request.AvailableNodes,
        }, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<AgentAction> adviceActions = _sanitizer.Sanitize(advice.Actions, request.AvailableNodes);
        string? adviceExplanation = _sanitizer.TrimExplanation(advice.Explanation);
        if (advice.Status == VisionAdviceStatus.Resolved && adviceActions.Count == 0)
            advice = advice with { Status = VisionAdviceStatus.GaveUp, Explanation = adviceExplanation ?? "No usable action." };

        switch (advice.Status)
        {
            case VisionAdviceStatus.GaveUp:
                return new StuckResolverResult { Kind = StuckResolutionKind.GaveUp, ReachedModel = true, Explanation = _sanitizer.TrimExplanation(advice.Explanation), Source = advice.AdvisorName };
            case VisionAdviceStatus.Failed:
                _logger.LogWarning("Vision advisor {Advisor} failed: {Reason}", advice.AdvisorName, advice.Explanation);
                return new StuckResolverResult { Kind = StuckResolutionKind.AdvisorFailed, ReachedModel = advice.ReachedModel, Explanation = advice.Explanation, Source = advice.AdvisorName };
        }

        var id = Guid.NewGuid();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var record = new SituationRecord
        {
            Id = id,
            Embedding = embedding,
            Context = request.Context,
            ImageReference = await SaveImageAsync(id, request.ImagePng, cancellationToken).ConfigureAwait(false),
            Actions = adviceActions,
            Explanation = adviceExplanation,
            Source = SituationSource.Ai,
            Status = SituationStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };
        Guid? savedId = id;
        try
        {
            await _store.SaveAsync(record, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Stuck on {Device}: {Advisor} proposed {Count} action(s), saved as situation {Id}", request.DeviceId, advice.AdvisorName, adviceActions.Count, id);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The advice cost quota: hand it back anyway, there is just no pattern to score.
            _logger.LogError(ex, "Stuck on {Device}: could not save the advice of {Advisor}; replaying it unsaved", request.DeviceId, advice.AdvisorName);
            savedId = null;
        }

        return new StuckResolverResult
        {
            Kind = StuckResolutionKind.NewAdvice,
            ReachedModel = true,
            Actions = adviceActions,
            SituationId = savedId,
            Explanation = adviceExplanation,
            Source = advice.AdvisorName,
        };
    }

    /// <summary>Result of replaying <see cref="StuckResolverResult.Actions"/>: updates the pattern score (and may retire it).</summary>
    public Task<SituationRecord?> ReportOutcomeAsync(Guid situationId, bool succeeded, CancellationToken cancellationToken = default)
        => _store.RecordOutcomeAsync(situationId, succeeded, cancellationToken);

    private async Task<IReadOnlyList<SituationMatch>> SearchAsync(StuckResolverRequest request, float[] embedding, CancellationToken cancellationToken)
    {
        try
        {
            return await _store.SearchAsync(new SituationQuery
            {
                Embedding = embedding,
                ProjectId = request.Context.ProjectId,
                ModuleId = _options.MatchModule ? request.Context.ModuleId : null,
                // A null module is the project graph, not "any module": node ids of other graphs would jump wrong.
                MatchModule = _options.MatchModule,
                TopK = _options.TopK,
                MinSimilarity = _options.MinSimilarity,
                IncludePending = _options.ReplayPendingPatterns,
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Stuck on {Device}: situation store search failed; treating it as no pattern", request.DeviceId);
            return [];
        }
    }

    private async Task<string?> SaveImageAsync(Guid id, ReadOnlyMemory<byte> png, CancellationToken cancellationToken)
    {
        if (_options.ProjectDirectory is null || png.IsEmpty)
            return null;

        string relative = Path.Combine("situations", id.ToString("N") + ".png");
        string path = Path.Combine(_options.ProjectDirectory, relative);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, png.ToArray(), cancellationToken).ConfigureAwait(false);
            return relative.Replace('\\', '/');
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The pattern is still useful without its picture (disk full, access denied, bad path...).
            _logger.LogWarning(ex, "Could not save situation image {Path}", path);
            return null;
        }
    }
}
