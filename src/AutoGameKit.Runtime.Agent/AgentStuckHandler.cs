using System.Drawing.Imaging;
using AutoGameKit.Agent;
using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Embedding.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using AgentKind = AutoGameKit.Agent.Enums.StuckResolutionKind;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// <see cref="IStuckHandler"/> backed by the Agent (Plan section 4): situation store first, then the vision advisor.
/// <list type="bullet">
/// <item>Each call builds its own <see cref="StuckResolver"/> whose AI quota is the call's <see cref="StuckContext.AiBudget"/>:
/// a replayed stored pattern takes nothing, an AI call takes one unit.</item>
/// <item>The unit is refunded only while the request has not reached the model: the advisor failed before sending it
/// (<see cref="AgentKind.AdvisorFailed"/> with <see cref="VisionAdvice.ReachedModel"/> false), threw, or was cancelled
/// before answering. Once the advisor answered with the model reached (new advice, "gave up", refusal, cut or broken
/// answer...) the unit stays counted, even when the call is cancelled afterwards.</item>
/// <item>Jumps are checked against <see cref="StuckContext.AvailableNodes"/> (sanitizer, then converter); they stay in the stuck graph.
/// The store is searched in the stuck graph only (a null module is the project graph); a stored pattern of another
/// module (store searched with <see cref="StuckResolverOptions.MatchModule"/> off) keeps its device actions but loses its jumps.</item>
/// <item>No frame, no usable action, or any failure: <see cref="StuckResolution.Unresolved"/>. Cancellation propagates.</item>
/// </list>
/// <para>
/// Also an <see cref="IStuckOutcomeObserver"/>: a resolution carrying a situation id (<see cref="StuckResolution.Tag"/>)
/// scores that pattern: <see cref="StuckOutcome.Escaped"/> is a success, <see cref="StuckOutcome.ReplayFailed"/> and
/// <see cref="StuckOutcome.StuckAgain"/> a failure, <see cref="StuckOutcome.Unknown"/> is ignored. A store error is logged.
/// </para>
/// Thread-safe as long as the embedder, store and advisor are.
/// </summary>
public sealed class AgentStuckHandler : IStuckHandler, IStuckOutcomeObserver
{
    /// <summary>Prefix of <see cref="StuckResolution.Note"/>; the situation id follows as <c>situation=&lt;guid&gt;</c>.</summary>
    public const string NotePrefix = "agent";

    private readonly IImageEmbedder _embedder;
    private readonly ISituationStore _store;
    private readonly IVisionAdvisor? _advisor;
    private readonly StuckResolverOptions _options;
    private readonly AgentActionSanitizer _sanitizer;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;

    /// <param name="advisor">Null = situation store only (no AI tier).</param>
    /// <param name="options">Its <see cref="StuckResolverOptions.ProjectDirectory"/> is used only when <see cref="StuckContext.ProjectDirectory"/> is null.</param>
    public AgentStuckHandler(
        IImageEmbedder embedder,
        ISituationStore store,
        IVisionAdvisor? advisor,
        StuckResolverOptions? options = null,
        AgentActionSanitizer? sanitizer = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null)
    {
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _advisor = advisor;
        _options = options ?? new StuckResolverOptions();
        _sanitizer = sanitizer ?? AgentActionSanitizer.Default;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<AgentStuckHandler>();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Raises or lowers the score of a replayed pattern (id from <see cref="TryGetSituationId"/>).</summary>
    public Task<SituationRecord?> ReportOutcomeAsync(Guid situationId, bool succeeded, CancellationToken cancellationToken = default)
        => _store.RecordOutcomeAsync(situationId, succeeded, cancellationToken);

    /// <summary>Situation id of a resolution made by this handler: its <see cref="StuckResolution.Tag"/>, else read back from its note.</summary>
    public static bool TryGetSituationId(StuckResolution? resolution, out Guid situationId)
    {
        if (resolution?.Tag is Guid tagged)
        {
            situationId = tagged;
            return true;
        }
        situationId = Guid.Empty;
        const string key = " situation=";
        string? note = resolution?.Note;
        if (note is null || !note.StartsWith(NotePrefix + ":", StringComparison.Ordinal))
            return false;
        int start = note.IndexOf(key, StringComparison.Ordinal);
        return start >= 0 && Guid.TryParse(note.AsSpan(start + key.Length, Math.Min(36, note.Length - start - key.Length)), out situationId);
    }

    public async Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Frame is null)
            return StuckResolution.Unresolved("Agent: no stuck screen to look at.");

        RuntimeBudgetQuota quota = new(context.AiBudget);
        IVisionAdvisor? advisor = _advisor is null ? null : new QuotaTrackingAdvisor(_advisor, quota);
        // Situation screenshots go to the folder of the project that is running; the option is the fallback.
        StuckResolverOptions options = context.ProjectDirectory is string directory ? _options with { ProjectDirectory = directory } : _options;
        StuckResolver resolver = new(_embedder, _store, quota, advisor, options, _loggerFactory.CreateLogger<StuckResolver>(), _timeProvider, _sanitizer);
        StuckResolverResult result;
        try
        {
            result = await ResolveAsync(resolver, context, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            quota.Refund();
            throw;
        }
        catch (Exception ex)
        {
            quota.Refund();
            _logger.LogError(ex, "Agent failed to resolve the stuck of {Device} at {Module}/{Node}.", context.DeviceKey, context.Module ?? "<project>", context.NodeId);
            return StuckResolution.Unresolved("Agent error: " + ex.Message);
        }

        if (result.Kind == AgentKind.AdvisorFailed && !result.ReachedModel)
            quota.Refund();
        if (!result.HasActions)
            return StuckResolution.Unresolved($"{NotePrefix}: {result.Kind} {result.Explanation}".TrimEnd());

        string note = $"{NotePrefix}:{result.Source} {result.Kind}"
            + (result.SituationId is Guid id ? $" situation={id}" : "")
            + (result.Explanation is null ? "" : " - " + result.Explanation);
        IReadOnlyList<AgentAction> actions = result.Actions;
        if (result.Kind == AgentKind.ReplayPattern && result.PatternContext is SituationContext saved
            && !string.Equals(saved.ModuleId, context.Module, StringComparison.OrdinalIgnoreCase))
        {
            // Node ids belong to the graph the pattern was saved in: a jump would land on a same-named node of another graph.
            _logger.LogWarning("Pattern {Id} was saved in {PatternModule}, stuck is in {Module}: dropping its jumps.",
                result.SituationId, saved.ModuleId ?? "<project>", context.Module ?? "<project>");
            actions = actions.Where(x => x.Kind != AgentActionKind.JumpToNode).ToList();
        }
        StuckResolution? resolution = AgentActionConverter.ToResolution(actions, context.AvailableNodes, note, _logger);
        if (resolution is null)
        {
            _logger.LogWarning("Agent answer for {Device} has no action Runtime can replay.", context.DeviceKey);
            return StuckResolution.Unresolved($"{NotePrefix}: no replayable action.");
        }
        return result.SituationId is Guid situation ? resolution with { Tag = situation } : resolution;
    }

    public async Task OnOutcomeAsync(StuckContext context, StuckResolution resolution, StuckOutcome outcome, CancellationToken cancellationToken)
    {
        bool? succeeded = outcome switch
        {
            StuckOutcome.Escaped => true,
            StuckOutcome.ReplayFailed or StuckOutcome.StuckAgain => false,
            _ => null,
        };
        if (succeeded is not bool value || !TryGetSituationId(resolution, out Guid id))
            return;
        try
        {
            await _store.RecordOutcomeAsync(id, value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Scoring is best effort: the session must not suffer from a store that is down.
            _logger.LogWarning(ex, "Could not record outcome {Outcome} of situation {Id}.", outcome, id);
        }
    }

    private Task<StuckResolverResult> ResolveAsync(StuckResolver resolver, StuckContext context, CancellationToken cancellationToken)
    {
        var frame = context.Frame!;
        byte[] png;
        using (MemoryStream stream = new())
        {
            frame.Image.Save(stream, ImageFormat.Png);
            png = stream.ToArray();
        }
        return ResolveWithImageAsync(resolver, context, new SearchImage(frame), png, cancellationToken);
    }

    private static async Task<StuckResolverResult> ResolveWithImageAsync(StuckResolver resolver, StuckContext context, SearchImage image,
        byte[] png, CancellationToken cancellationToken)
    {
        using (image)
        {
            return await resolver.ResolveAsync(new StuckResolverRequest
            {
                Image = image,
                ImagePng = png,
                DeviceId = context.DeviceKey,
                Context = new SituationContext
                {
                    ProjectId = context.ProjectName,
                    ModuleId = context.Module,
                    NodeId = context.NodeId,
                    ScreenWidth = context.Frame!.Size.Width,
                    ScreenHeight = context.Frame.Size.Height,
                },
                Goal = $"Stuck ({context.Reason}) at {context.Module ?? "<project>"}/{context.NodeId} ({context.NodeType}): {context.Message}",
                RecentHistory = context.RecentSteps.Select(x => x.ToString()).ToList(),
                AvailableNodes = context.AvailableNodes,
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
