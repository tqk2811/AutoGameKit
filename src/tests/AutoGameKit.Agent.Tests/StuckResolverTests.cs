using System.Drawing;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Quotas;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Embedding.Interfaces;

namespace AutoGameKit.Agent.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class FakeEmbedder : IImageEmbedder
{
    public float[] Next { get; set; } = TestData.Vector(8, 0);

    public int Dimension => 8;

    public float[] Embed(SearchImage image) => Next;
}

internal sealed class FakeAdvisor : IVisionAdvisor
{
    public VisionAdvice Answer { get; set; } = new()
    {
        Status = VisionAdviceStatus.Resolved,
        AdvisorName = "fake",
        Explanation = "tap close",
        Actions = [new AgentAction { Kind = AgentActionKind.Tap, X = 0.9, Y = 0.1 }],
    };

    public int Calls { get; private set; }

    public VisionAdviceRequest? LastRequest { get; private set; }

    public string Name => "fake";

    public Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastRequest = request;
        return Task.FromResult(Answer with { });
    }
}

public sealed class AiQuotaTests
{
    [Fact]
    public void SlidingWindow_LimitsPerDeviceAndFreesSlotsAfterAnHour()
    {
        var time = new ManualTimeProvider();
        var quota = new SlidingWindowAiQuota(2, timeProvider: time);

        Assert.True(quota.TryAcquire("a", out _));
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.True(quota.TryAcquire("a", out _));
        Assert.False(quota.TryAcquire("a", out TimeSpan retryAfter));
        Assert.Equal(TimeSpan.FromMinutes(50), retryAfter);
        Assert.True(quota.TryAcquire("b", out _));
        Assert.Equal(0, quota.GetRemaining("a"));

        time.Advance(TimeSpan.FromMinutes(50));
        Assert.Equal(1, quota.GetRemaining("a"));
        Assert.True(quota.TryAcquire("a", out _));
    }
}

public sealed class StuckResolverTests : IDisposable
{
    private readonly Bitmap _bitmap = new(16, 16);
    private readonly SearchImage _image;
    private readonly FakeEmbedder _embedder = new();
    private readonly FakeAdvisor _advisor = new();
    private readonly InMemorySituationStore _store = new();
    private readonly string _project = Path.Combine(Path.GetTempPath(), "agk-resolver", Guid.NewGuid().ToString("N")[..8]);

    public StuckResolverTests() => _image = new SearchImage(_bitmap);

    private StuckResolverRequest Request(string device = "dev1", string module = "login") => new()
    {
        Image = _image,
        ImagePng = new byte[] { 1, 2, 3 },
        Context = new SituationContext { ProjectId = "p1", ModuleId = module, NodeId = "n1", ScreenWidth = 16, ScreenHeight = 16 },
        DeviceId = device,
        Goal = "claim reward",
    };

    private StuckResolver Resolver(IAiQuota? quota = null, IVisionAdvisor? advisor = null, bool withAdvisor = true)
        => new(_embedder, _store, quota ?? new SlidingWindowAiQuota(10), withAdvisor ? advisor ?? _advisor : null,
            new StuckResolverOptions { ProjectDirectory = _project, MinSimilarity = 0.9f });

    [Fact]
    public async Task NoPattern_AsksAdvisor_SavesPendingPattern_ThenReplaysItNextTime()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StuckResolver resolver = Resolver();

        StuckResolverResult first = await resolver.ResolveAsync(Request(), ct);
        Assert.Equal(StuckResolutionKind.NewAdvice, first.Kind);
        Assert.Equal("fake", first.Source);
        Assert.Equal("claim reward", _advisor.LastRequest!.Goal);

        SituationRecord saved = (await _store.GetAsync(first.SituationId!.Value, ct))!;
        Assert.Equal(SituationStatus.Pending, saved.Status);
        Assert.Equal(SituationSource.Ai, saved.Source);
        Assert.Equal(_advisor.Answer.Actions, saved.Actions);
        Assert.True(File.Exists(Path.Combine(_project, saved.ImageReference!)));

        // Slightly different screen of the same popup: RAG answers, no AI call.
        _embedder.Next = TestData.Vector(8, 0, tilt: 0.1);
        StuckResolverResult second = await resolver.ResolveAsync(Request(), ct);
        Assert.Equal(StuckResolutionKind.ReplayPattern, second.Kind);
        Assert.Equal(first.SituationId, second.SituationId);
        Assert.Equal(StuckResolver.RagSource, second.Source);
        Assert.Equal(1, _advisor.Calls);
    }

    [Fact]
    public async Task ReportOutcome_RepeatedFailures_RetirePattern_AndAdvisorIsAskedAgain()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StuckResolver resolver = Resolver();
        Guid id = (await resolver.ResolveAsync(Request(), ct)).SituationId!.Value;

        for (int i = 0; i < 3; i++)
            await resolver.ReportOutcomeAsync(id, succeeded: false, ct);
        Assert.Equal(SituationStatus.Retired, (await _store.GetAsync(id, ct))!.Status);

        StuckResolverResult again = await resolver.ResolveAsync(Request(), ct);
        Assert.Equal(StuckResolutionKind.NewAdvice, again.Kind);
        Assert.NotEqual(id, again.SituationId);
        Assert.Equal(2, _advisor.Calls);
    }

    [Fact]
    public async Task ReportOutcome_Success_IncreasesScore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StuckResolver resolver = Resolver();
        Guid id = (await resolver.ResolveAsync(Request(), ct)).SituationId!.Value;
        SituationRecord? updated = await resolver.ReportOutcomeAsync(id, succeeded: true, ct);
        Assert.Equal(1, updated!.SuccessCount);
        Assert.True(SituationScoring.Reliability(updated) > 0.5);
    }

    [Fact]
    public async Task QuotaSpent_DoesNotCallAdvisor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StuckResolver resolver = Resolver(new SlidingWindowAiQuota(1));
        await resolver.ResolveAsync(Request(module: "a"), ct);

        StuckResolverResult result = await resolver.ResolveAsync(Request(module: "b"), ct);
        Assert.Equal(StuckResolutionKind.QuotaExceeded, result.Kind);
        Assert.NotNull(result.RetryAfter);
        Assert.Equal(1, _advisor.Calls);

        // Another device still has its own budget.
        Assert.Equal(StuckResolutionKind.NewAdvice, (await resolver.ResolveAsync(Request(device: "dev2", module: "c"), ct)).Kind);
    }

    [Fact]
    public async Task AdvisorGivesUpOrFails_NothingSaved()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _advisor.Answer = new VisionAdvice { Status = VisionAdviceStatus.GaveUp, AdvisorName = "fake", Explanation = "payment" };
        Assert.Equal(StuckResolutionKind.GaveUp, (await Resolver().ResolveAsync(Request(), ct)).Kind);

        _advisor.Answer = VisionAdvice.Failed("fake", "HTTP 500", reachedModel: false);
        StuckResolverResult failed = await Resolver().ResolveAsync(Request(), ct);
        Assert.Equal(StuckResolutionKind.AdvisorFailed, failed.Kind);
        Assert.False(failed.ReachedModel);

        _advisor.Answer = VisionAdvice.Failed("fake", "refusal", reachedModel: true);
        Assert.True((await Resolver().ResolveAsync(Request(), ct)).ReachedModel);
        Assert.False(failed.HasActions);
        Assert.Empty(await _store.ListAsync("p1", cancellationToken: ct));
    }

    [Fact]
    public async Task NoAdvisor_ReturnsNoAdvisor()
        => Assert.Equal(StuckResolutionKind.NoAdvisor, (await Resolver(withAdvisor: false).ResolveAsync(Request(), TestContext.Current.CancellationToken)).Kind);

    [Fact]
    public async Task PatternOfOtherModule_NotReplayed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StuckResolver resolver = Resolver();
        await resolver.ResolveAsync(Request(module: "shop"), ct);
        Assert.Equal(StuckResolutionKind.NewAdvice, (await resolver.ResolveAsync(Request(module: "login"), ct)).Kind);
    }

    public void Dispose()
    {
        _image.Dispose();
        _bitmap.Dispose();
        QdrantTestEnvironment.DeleteDirectory(_project);
    }
}
