using System.Drawing;
using System.Security.AccessControl;
using System.Security.Principal;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Quotas;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Vision;

namespace AutoGameKit.Agent.Tests;

/// <summary>In-memory store whose search or save can be made to throw (Qdrant down, disk full...).</summary>
internal sealed class FlakyStore : ISituationStore
{
    public InMemorySituationStore Inner { get; } = new();

    public bool FailSearch { get; set; }

    public bool FailSave { get; set; }

    public Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default)
        => FailSave ? throw new IOException("store down") : Inner.SaveAsync(record, cancellationToken);

    public Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Inner.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default)
        => FailSearch ? throw new InvalidOperationException("store down") : Inner.SearchAsync(query, cancellationToken);

    public Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default) => Inner.RecordOutcomeAsync(id, succeeded, cancellationToken);

    public Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default) => Inner.SetStatusAsync(id, status, cancellationToken);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) => Inner.DeleteAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default)
        => Inner.ListAsync(projectId, status, cancellationToken);
}

public sealed class StuckResolverRobustnessTests : IDisposable
{
    private readonly Bitmap _bitmap = new(16, 16);
    private readonly SearchImage _image;
    private readonly FakeEmbedder _embedder = new();
    private readonly FakeAdvisor _advisor = new();
    private readonly FlakyStore _store = new();

    public StuckResolverRobustnessTests() => _image = new SearchImage(_bitmap);

    private StuckResolverRequest Request(IReadOnlyList<string>? nodes = null) => new()
    {
        Image = _image,
        ImagePng = new byte[] { 1, 2, 3 },
        Context = new SituationContext { ProjectId = "p1", ModuleId = "login", NodeId = "n1", ScreenWidth = 16, ScreenHeight = 16 },
        DeviceId = "dev1",
        AvailableNodes = nodes,
    };

    private StuckResolver Resolver(int maxPendingReplays = 5)
        => new(_embedder, _store, new SlidingWindowAiQuota(10), _advisor, new StuckResolverOptions { MinSimilarity = 0.9f, MaxPendingReplays = maxPendingReplays });

    private SituationRecord Stored(SituationStatus status, int success, int failure, params AgentAction[] actions)
        => TestData.Record(TestData.Vector(8, 0), status: status, success: success, failure: failure) with { Actions = actions };

    [Fact]
    public async Task SearchFails_TreatedAsNoPattern_AdvisorStillAsked()
    {
        _store.FailSearch = true;
        StuckResolverResult result = await Resolver().ResolveAsync(Request(), TestContext.Current.CancellationToken);
        Assert.Equal(StuckResolutionKind.NewAdvice, result.Kind);
        Assert.Equal(1, _advisor.Calls);
    }

    [Fact]
    public async Task SaveFails_AdviceStillReturned_WithoutSituationId()
    {
        _store.FailSave = true;
        StuckResolverResult result = await Resolver().ResolveAsync(Request(), TestContext.Current.CancellationToken);
        Assert.Equal(StuckResolutionKind.NewAdvice, result.Kind);
        Assert.Null(result.SituationId);
        Assert.Equal(_advisor.Answer.Actions, result.Actions);
    }

    [Fact]
    public async Task ImageFolderAccessDenied_AdviceStillReturned()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string project = Path.Combine(Path.GetTempPath(), "agk-sr", Guid.NewGuid().ToString("N")[..8]);
        var situations = new DirectoryInfo(Path.Combine(project, "situations"));
        situations.Create();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        DirectorySecurity security = situations.GetAccessControl();
        security.AddAccessRule(deny);
        situations.SetAccessControl(security);
        try
        {
            var resolver = new StuckResolver(_embedder, _store, new SlidingWindowAiQuota(10), _advisor,
                new StuckResolverOptions { MinSimilarity = 0.9f, ProjectDirectory = project });

            StuckResolverResult result = await resolver.ResolveAsync(Request(), ct);

            Assert.Equal(StuckResolutionKind.NewAdvice, result.Kind);
            Assert.Equal(_advisor.Answer.Actions, result.Actions);
            Assert.NotNull(result.SituationId);
            Assert.Null((await _store.Inner.GetAsync(result.SituationId!.Value, ct))!.ImageReference);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            situations.SetAccessControl(security);
            Directory.Delete(project, recursive: true);
        }
    }

    [Fact]
    public async Task PendingPatternReplayedMaxTimes_NotReplayedAnymore()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tap = new AgentAction { Kind = AgentActionKind.Tap, X = 0.1, Y = 0.1 };
        SituationRecord worn = Stored(SituationStatus.Pending, success: 4, failure: 1, tap);
        await _store.Inner.SaveAsync(worn, ct);

        StuckResolverResult result = await Resolver().ResolveAsync(Request(), ct);

        Assert.Equal(StuckResolutionKind.NewAdvice, result.Kind);
        Assert.NotEqual(worn.Id, result.SituationId);

        // Same counts once approved: replayed.
        await _store.Inner.SetStatusAsync(worn.Id, SituationStatus.Approved, ct);
        Assert.Equal(worn.Id, (await Resolver().ResolveAsync(Request(), ct)).SituationId);
    }

    [Fact]
    public async Task PendingPatternBelowLimit_Replayed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord young = Stored(SituationStatus.Pending, success: 3, failure: 1, new AgentAction { Kind = AgentActionKind.Back });
        await _store.Inner.SaveAsync(young, ct);
        Assert.Equal(StuckResolutionKind.ReplayPattern, (await Resolver().ResolveAsync(Request(), ct)).Kind);
    }

    [Fact]
    public async Task StoredPattern_IsSanitizedBeforeReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SituationRecord edited = Stored(
            SituationStatus.Approved, 0, 0,
            new AgentAction { Kind = AgentActionKind.Key, Key = "Power" },
            new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "admin" },
            new AgentAction { Kind = AgentActionKind.Wait, DurationMs = 600_000 },
            new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" });
        await _store.Inner.SaveAsync(edited, ct);

        StuckResolverResult result = await Resolver().ResolveAsync(Request(nodes: ["home"]), ct);

        Assert.Equal(StuckResolutionKind.ReplayPattern, result.Kind);
        Assert.Equal(
            [new AgentAction { Kind = AgentActionKind.Wait, DurationMs = 30_000 }, new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" }],
            result.Actions);
    }

    [Fact]
    public async Task StoredPatternWithNothingSafeLeft_Skipped()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await _store.Inner.SaveAsync(Stored(SituationStatus.Approved, 0, 0, new AgentAction { Kind = AgentActionKind.Key, Key = "Power" }), ct);
        Assert.Equal(StuckResolutionKind.NewAdvice, (await Resolver().ResolveAsync(Request(), ct)).Kind);
    }

    [Fact]
    public async Task AdviceFromACustomAdvisor_IsSanitizedBeforeSaving()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _advisor.Answer = new VisionAdvice
        {
            Status = VisionAdviceStatus.Resolved,
            AdvisorName = "fake",
            Explanation = new string('e', 3000),
            Actions = Enumerable.Range(0, 20).Select(_ => new AgentAction { Kind = AgentActionKind.Back }).ToArray(),
        };

        StuckResolverResult result = await Resolver().ResolveAsync(Request(), ct);

        Assert.Equal(10, result.Actions.Count);
        SituationRecord saved = (await _store.GetAsync(result.SituationId!.Value, ct))!;
        Assert.Equal(10, saved.Actions.Count);
        Assert.Equal(1000, saved.Explanation!.Length);
    }

    public void Dispose()
    {
        _image.Dispose();
        _bitmap.Dispose();
    }
}
