using System.Globalization;
using System.Text.Json;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace AutoGameKit.Agent.Situations.QdrantStore;

/// <summary>
/// <see cref="ISituationStore"/> on Qdrant through the official gRPC client. One point per situation (id = situation
/// id, cosine vector = embedding); context, actions and scores live in the payload.
/// <para>
/// <see cref="RecordOutcomeAsync"/> is read-modify-write: two devices reporting the same pattern at the same
/// instant may lose one count. Accepted: counts only steer ranking.
/// </para>
/// </summary>
public sealed class QdrantSituationStore : ISituationStore
{
    internal const string ProjectIdKey = "project_id";
    internal const string GameIdKey = "game_id";
    internal const string ModuleIdKey = "module_id";
    internal const string NodeIdKey = "node_id";
    internal const string ScreenWidthKey = "screen_width";
    internal const string ScreenHeightKey = "screen_height";
    internal const string ImageReferenceKey = "image_ref";
    internal const string ActionsKey = "actions_json";
    internal const string ExplanationKey = "explanation";
    internal const string SourceKey = "source";
    internal const string StatusKey = "status";
    internal const string SuccessCountKey = "success_count";
    internal const string FailureCountKey = "failure_count";
    internal const string LastOutcomeKey = "last_outcome";
    internal const string CreatedAtKey = "created_at";
    internal const string UpdatedAtKey = "updated_at";

    private const uint ScrollPageSize = 256;
    private static readonly string[] KeywordIndexFields = [ProjectIdKey, ModuleIdKey, StatusKey];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly QdrantClient _client;
    private readonly QdrantSituationStoreOptions _options;
    private readonly SituationScoring _scoring;
    private readonly SemaphoreSlim _ensureLock = new(1, 1);
    private volatile bool _collectionReady;

    /// <param name="client">Owned by the caller (see <see cref="QdrantSituationStoreHost"/>).</param>
    public QdrantSituationStore(QdrantClient client, QdrantSituationStoreOptions options, SituationScoring? scoring = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _scoring = scoring ?? new SituationScoring();
    }

    public string CollectionName => _options.ResolvedCollectionName;

    public async Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Embedding.Length != _options.Dimension)
            throw new ArgumentException($"Embedding has {record.Embedding.Length} values, the store expects {_options.Dimension}.", nameof(record));

        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);
        await _client.UpsertAsync(CollectionName, [ToPoint(record)], wait: true, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RetrievedPoint> points = await _client.RetrieveAsync(CollectionName, id, withPayload: true, withVectors: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        return points.Count == 0 ? null : FromPayload(id, points[0].Payload, ReadVector(points[0].Vectors));
    }

    public async Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);

        var filter = new Filter();
        filter.Must.Add(Conditions.MatchKeyword(ProjectIdKey, query.ProjectId));
        if (query.ModuleId is not null)
            filter.Must.Add(Conditions.MatchKeyword(ModuleIdKey, query.ModuleId));
        else if (query.MatchModule)
            filter.Must.Add(Conditions.IsEmpty(ModuleIdKey)); // project graph: saved without module_id
        List<string> statuses = [SituationStatus.Approved.ToString()];
        if (query.IncludePending)
            statuses.Add(SituationStatus.Pending.ToString());
        filter.Must.Add(Conditions.Match(StatusKey, statuses));

        IReadOnlyList<ScoredPoint> hits = await _client.QueryAsync(
            CollectionName,
            query: query.Embedding,
            filter: filter,
            limit: (ulong)Math.Max(1, query.TopK),
            payloadSelector: true,
            vectorsSelector: true,
            scoreThreshold: query.MinSimilarity,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return hits
            .Select(hit =>
            {
                SituationRecord record = FromPayload(Guid.Parse(hit.Id.Uuid), hit.Payload, ReadVector(hit.Vectors));
                return new SituationMatch { Record = record, Similarity = hit.Score, RankScore = SituationScoring.RankScore(record, hit.Score) };
            })
            .OrderByDescending(x => x.RankScore)
            .ToList();
    }

    public async Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default)
    {
        SituationRecord? record = await GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (record is null)
            return null;

        SituationRecord updated = _scoring.ApplyOutcome(record, succeeded);
        await _client.SetPayloadAsync(
            CollectionName,
            new Dictionary<string, Value>
            {
                [SuccessCountKey] = updated.SuccessCount,
                [FailureCountKey] = updated.FailureCount,
                [LastOutcomeKey] = succeeded,
                [StatusKey] = updated.Status.ToString(),
                [UpdatedAtKey] = FormatDate(updated.UpdatedAt),
            },
            id,
            wait: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default)
    {
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);
        await _client.SetPayloadAsync(
            CollectionName,
            new Dictionary<string, Value> { [StatusKey] = status.ToString(), [UpdatedAtKey] = FormatDate(DateTimeOffset.UtcNow) },
            id,
            wait: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);
        await _client.DeleteAsync(CollectionName, id, wait: true, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default)
    {
        await EnsureCollectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = new Filter();
        filter.Must.Add(Conditions.MatchKeyword(ProjectIdKey, projectId));
        if (status is not null)
            filter.Must.Add(Conditions.MatchKeyword(StatusKey, status.Value.ToString()));

        var records = new List<SituationRecord>();
        PointId? offset = null;
        do
        {
            ScrollResponse page = await _client.ScrollAsync(CollectionName, filter, ScrollPageSize, offset, payloadSelector: true, vectorsSelector: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            records.AddRange(page.Result.Select(p => FromPayload(Guid.Parse(p.Id.Uuid), p.Payload, ReadVector(p.Vectors))));
            offset = page.NextPageOffset;
        }
        while (offset is not null);

        return records.OrderByDescending(x => x.CreatedAt).ToList();
    }

    private async Task EnsureCollectionAsync(CancellationToken cancellationToken)
    {
        if (_collectionReady)
            return;

        await _ensureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_collectionReady)
                return;

            if (!await _client.CollectionExistsAsync(CollectionName, cancellationToken).ConfigureAwait(false))
            {
                await _client.CreateCollectionAsync(
                    CollectionName,
                    new VectorParams { Size = (ulong)_options.Dimension, Distance = Distance.Cosine },
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                foreach (string field in KeywordIndexFields)
                    await _client.CreatePayloadIndexAsync(CollectionName, field, PayloadSchemaType.Keyword, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // A collection made for another embedder: fail with the cause instead of a gRPC error on every upsert/search.
                CollectionInfo info = await _client.GetCollectionInfoAsync(CollectionName, cancellationToken).ConfigureAwait(false);
                VectorsConfig vectors = info.Config.Params.VectorsConfig;
                ulong? size = vectors.ConfigCase == VectorsConfig.ConfigOneofCase.Params ? vectors.Params.Size : null;
                if (size != (ulong)_options.Dimension)
                {
                    throw new InvalidOperationException(
                        $"Qdrant collection '{CollectionName}' holds {(size is null ? "named/multiple vectors" : size + "-dimension vectors")}, "
                        + $"the store is configured for {_options.Dimension}. Use another collection name or delete that collection.");
                }
            }

            _collectionReady = true;
        }
        finally
        {
            _ensureLock.Release();
        }
    }

    private static PointStruct ToPoint(SituationRecord record)
    {
        var point = new PointStruct { Id = record.Id, Vectors = record.Embedding };
        var payload = point.Payload;
        payload[ProjectIdKey] = record.Context.ProjectId;
        SetIfNotNull(payload, GameIdKey, record.Context.GameId);
        SetIfNotNull(payload, ModuleIdKey, record.Context.ModuleId);
        SetIfNotNull(payload, NodeIdKey, record.Context.NodeId);
        payload[ScreenWidthKey] = record.Context.ScreenWidth;
        payload[ScreenHeightKey] = record.Context.ScreenHeight;
        SetIfNotNull(payload, ImageReferenceKey, record.ImageReference);
        payload[ActionsKey] = JsonSerializer.Serialize(record.Actions, JsonOptions);
        SetIfNotNull(payload, ExplanationKey, record.Explanation);
        payload[SourceKey] = record.Source.ToString();
        payload[StatusKey] = record.Status.ToString();
        payload[SuccessCountKey] = record.SuccessCount;
        payload[FailureCountKey] = record.FailureCount;
        if (record.LastOutcomeSucceeded is bool last)
            payload[LastOutcomeKey] = last;
        payload[CreatedAtKey] = FormatDate(record.CreatedAt);
        payload[UpdatedAtKey] = FormatDate(record.UpdatedAt);
        return point;
    }

    internal static SituationRecord FromPayload(Guid id, IDictionary<string, Value> payload, float[] embedding)
    {
        string? Text(string key) => payload.TryGetValue(key, out Value? v) && v.KindCase == Value.KindOneofCase.StringValue ? v.StringValue : null;
        long Number(string key) => payload.TryGetValue(key, out Value? v) && v.KindCase == Value.KindOneofCase.IntegerValue ? v.IntegerValue : 0;

        return new SituationRecord
        {
            Id = id,
            Embedding = embedding,
            Context = new SituationContext
            {
                ProjectId = Text(ProjectIdKey) ?? string.Empty,
                GameId = Text(GameIdKey),
                ModuleId = Text(ModuleIdKey),
                NodeId = Text(NodeIdKey),
                ScreenWidth = (int)Number(ScreenWidthKey),
                ScreenHeight = (int)Number(ScreenHeightKey),
            },
            ImageReference = Text(ImageReferenceKey),
            Actions = JsonSerializer.Deserialize<List<AgentAction>>(Text(ActionsKey) ?? "[]", JsonOptions) ?? [],
            Explanation = Text(ExplanationKey),
            Source = Enum.TryParse(Text(SourceKey), out SituationSource source) ? source : SituationSource.Ai,
            Status = Enum.TryParse(Text(StatusKey), out SituationStatus status) ? status : SituationStatus.Pending,
            SuccessCount = (int)Number(SuccessCountKey),
            FailureCount = (int)Number(FailureCountKey),
            LastOutcomeSucceeded = payload.TryGetValue(LastOutcomeKey, out Value? last) && last.KindCase == Value.KindOneofCase.BoolValue ? last.BoolValue : null,
            CreatedAt = ParseDate(Text(CreatedAtKey)),
            UpdatedAt = ParseDate(Text(UpdatedAtKey)),
        };
    }

    /// <summary>Qdrant 1.19 returns the dense vector in <c>Dense</c>; the obsolete <c>Data</c> field comes back empty.</summary>
    private static float[] ReadVector(VectorsOutput? vectors)
    {
        VectorOutput? vector = vectors?.Vector;
        if (vector is null)
            return [];
        return vector.Dense?.Data.ToArray() ?? [];
    }

    private static void SetIfNotNull(IDictionary<string, Value> payload, string key, string? value)
    {
        if (value is not null)
            payload[key] = value;
    }

    private static string FormatDate(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsed) ? parsed : DateTimeOffset.MinValue;
}
