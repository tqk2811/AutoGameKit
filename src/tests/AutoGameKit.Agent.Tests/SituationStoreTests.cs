using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Agent.Situations.QdrantStore;
using AutoGameKit.Qdrant.Hosting.Models;

namespace AutoGameKit.Agent.Tests;

public sealed class SituationScoringTests
{
    [Fact]
    public void Reliability_NewPatternIsHalf()
        => Assert.Equal(0.5, SituationScoring.Reliability(TestData.Record(TestData.Vector(4, 0))));

    [Fact]
    public void ApplyOutcome_RepeatedFailures_RetiresPattern()
    {
        var scoring = new SituationScoring(minFailuresToRetire: 3);
        SituationRecord record = TestData.Record(TestData.Vector(4, 0));
        record = scoring.ApplyOutcome(record, false);
        record = scoring.ApplyOutcome(record, false);
        Assert.Equal(SituationStatus.Pending, record.Status);
        record = scoring.ApplyOutcome(record, false);
        Assert.Equal(SituationStatus.Retired, record.Status);
        Assert.Equal(3, record.FailureCount);
        Assert.False(record.LastOutcomeSucceeded);
    }

    [Fact]
    public void ApplyOutcome_FailuresWithManySuccesses_KeepsPattern()
    {
        var scoring = new SituationScoring(minFailuresToRetire: 3);
        SituationRecord record = TestData.Record(TestData.Vector(4, 0), success: 10, failure: 2);
        record = scoring.ApplyOutcome(record, false);
        Assert.Equal(SituationStatus.Pending, record.Status);
    }

    [Fact]
    public void ApplyOutcome_RejectedStaysRejected()
    {
        var scoring = new SituationScoring(minFailuresToRetire: 1);
        SituationRecord record = scoring.ApplyOutcome(TestData.Record(TestData.Vector(4, 0), status: SituationStatus.Rejected), false);
        Assert.Equal(SituationStatus.Rejected, record.Status);
    }
}

/// <summary>Same contract run against both stores; the Qdrant variant needs a real qdrant.exe (skipped otherwise).</summary>
public abstract class SituationStoreContractTests
{
    protected const int Dimension = 8;

    protected abstract Task<ISituationStore> CreateStoreAsync();

    [Fact]
    public async Task Search_FiltersByProjectModuleStatusAndThreshold_RanksByReliability()
    {
        ISituationStore store = await CreateStoreAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord exact = TestData.Record(TestData.Vector(Dimension, 0), failure: 2);
        SituationRecord close = TestData.Record(TestData.Vector(Dimension, 0, tilt: 0.2), success: 9);   // cos 0.98
        SituationRecord far = TestData.Record(TestData.Vector(Dimension, 0, tilt: 1.2));                 // cos 0.36
        SituationRecord otherProject = TestData.Record(TestData.Vector(Dimension, 0), projectId: "p2");
        SituationRecord otherModule = TestData.Record(TestData.Vector(Dimension, 0), moduleId: "shop");
        SituationRecord rejected = TestData.Record(TestData.Vector(Dimension, 0), status: SituationStatus.Rejected);
        foreach (SituationRecord r in new[] { exact, close, far, otherProject, otherModule, rejected })
            await store.SaveAsync(r, ct);

        IReadOnlyList<SituationMatch> hits = await store.SearchAsync(
            new SituationQuery { Embedding = TestData.Vector(Dimension, 0), ProjectId = "p1", ModuleId = "login", MinSimilarity = 0.9f }, ct);

        Assert.Equal([close.Id, exact.Id], hits.Select(x => x.Record.Id).ToArray());
        Assert.InRange(hits[1].Similarity, 0.999f, 1.001f);

        IReadOnlyList<SituationMatch> approvedOnly = await store.SearchAsync(
            new SituationQuery { Embedding = TestData.Vector(Dimension, 0), ProjectId = "p1", IncludePending = false }, ct);
        Assert.Empty(approvedOnly);
    }

    [Fact]
    public async Task Search_MatchModuleWithNullModule_ReturnsOnlyProjectGraphSituations()
    {
        ISituationStore store = await CreateStoreAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord root = TestData.Record(TestData.Vector(Dimension, 5), moduleId: null);
        SituationRecord inModule = TestData.Record(TestData.Vector(Dimension, 5), moduleId: "login");
        await store.SaveAsync(root, ct);
        await store.SaveAsync(inModule, ct);

        IReadOnlyList<SituationMatch> rootOnly = await store.SearchAsync(
            new SituationQuery { Embedding = TestData.Vector(Dimension, 5), ProjectId = "p1", MatchModule = true }, ct);
        IReadOnlyList<SituationMatch> any = await store.SearchAsync(
            new SituationQuery { Embedding = TestData.Vector(Dimension, 5), ProjectId = "p1" }, ct);

        Assert.Equal([root.Id], rootOnly.Select(x => x.Record.Id).ToArray());
        Assert.Equal(2, any.Count);
    }

    [Fact]
    public async Task SaveGet_RoundTripsAllFields()
    {
        ISituationStore store = await CreateStoreAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord record = TestData.Record(TestData.Vector(Dimension, 3), status: SituationStatus.Approved, success: 2, failure: 1);
        await store.SaveAsync(record, ct);

        SituationRecord? loaded = await store.GetAsync(record.Id, ct);
        Assert.NotNull(loaded);
        Assert.Equal(record.Context, loaded.Context);
        Assert.Equal(record.Actions, loaded.Actions);
        Assert.Equal(record.Explanation, loaded.Explanation);
        Assert.Equal(record.ImageReference, loaded.ImageReference);
        Assert.Equal(SituationStatus.Approved, loaded.Status);
        Assert.Equal((2, 1), (loaded.SuccessCount, loaded.FailureCount));
        Assert.Equal(record.Embedding, loaded.Embedding);
        Assert.Equal(record.CreatedAt.ToUnixTimeMilliseconds(), loaded.CreatedAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task RecordOutcome_UpdatesCountsAndRetiresFailingPattern()
    {
        ISituationStore store = await CreateStoreAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord record = TestData.Record(TestData.Vector(Dimension, 1));
        await store.SaveAsync(record, ct);

        Assert.Equal(1, (await store.RecordOutcomeAsync(record.Id, true, ct))!.SuccessCount);
        for (int i = 0; i < 4; i++)
            await store.RecordOutcomeAsync(record.Id, false, ct);

        SituationRecord? loaded = await store.GetAsync(record.Id, ct);
        Assert.Equal(SituationStatus.Retired, loaded!.Status);
        Assert.Equal(4, loaded.FailureCount);
        Assert.Empty(await store.SearchAsync(new SituationQuery { Embedding = TestData.Vector(Dimension, 1), ProjectId = "p1" }, ct));
        Assert.Null(await store.RecordOutcomeAsync(Guid.NewGuid(), true, ct));
    }

    [Fact]
    public async Task SetStatusListDelete()
    {
        ISituationStore store = await CreateStoreAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord a = TestData.Record(TestData.Vector(Dimension, 2));
        SituationRecord b = TestData.Record(TestData.Vector(Dimension, 4));
        await store.SaveAsync(a, ct);
        await store.SaveAsync(b, ct);

        await store.SetStatusAsync(a.Id, SituationStatus.Approved, ct);
        Assert.Equal([a.Id], (await store.ListAsync("p1", SituationStatus.Approved, ct)).Select(x => x.Id).ToArray());
        Assert.Equal(2, (await store.ListAsync("p1", cancellationToken: ct)).Count);

        await store.DeleteAsync(b.Id, ct);
        Assert.Null(await store.GetAsync(b.Id, ct));
    }
}

public sealed class InMemorySituationStoreTests : SituationStoreContractTests
{
    protected override Task<ISituationStore> CreateStoreAsync() => Task.FromResult<ISituationStore>(new InMemorySituationStore());
}

[Trait("Category", "Integration")]
public sealed class QdrantSituationStoreTests : SituationStoreContractTests, IAsyncDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly string _project = QdrantTestEnvironment.NewProjectDirectory();
    private QdrantSituationStoreHost? _host;

    protected override async Task<ISituationStore> CreateStoreAsync()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        _host = await QdrantSituationStoreHost.OpenAsync(
            new QdrantConnectionOptions { Mode = QdrantMode.Local, Local = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = _project } },
            new QdrantSituationStoreOptions { Dimension = Dimension },
            _http,
            cancellationToken: TestContext.Current.CancellationToken);
        return _host.Store;
    }

    [Fact]
    public async Task ExistingCollectionWithOtherDimension_FailsWithAClearError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ISituationStore store = await CreateStoreAsync();
        await store.SaveAsync(TestData.Record(TestData.Vector(Dimension, 0)), ct);

        await using QdrantSituationStoreHost other = await QdrantSituationStoreHost.OpenAsync(
            new QdrantConnectionOptions { Mode = QdrantMode.Local, Local = new QdrantHostOptions { InstallDirectory = await QdrantTestEnvironment.RequireInstallDirectoryAsync(), ProjectDirectory = _project } },
            new QdrantSituationStoreOptions { Dimension = Dimension * 2, CollectionName = "situations_" + Dimension },
            _http,
            cancellationToken: ct);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => other.Store.ListAsync("p1", cancellationToken: ct));
        Assert.Contains(Dimension + "-dimension", ex.Message);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        _http.Dispose();
        QdrantTestEnvironment.DeleteDirectory(_project);
    }
}
