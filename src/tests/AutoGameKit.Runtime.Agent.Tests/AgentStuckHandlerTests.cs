using System.Drawing;
using AutoGameKit.Agent;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Situations;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Embedding.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using RuntimeKind = AutoGameKit.Runtime.Enums.StuckResolutionKind;

namespace AutoGameKit.Runtime.Agent.Tests;

internal sealed class FakeEmbedder : IImageEmbedder
{
    public static float[] Vector => [1, 0, 0, 0];

    public int Dimension => 4;

    public float[] Embed(SearchImage image) => Vector;
}

internal sealed class FakeBudget(int remaining) : IAiCallBudget
{
    private long _next;

    public int Remaining { get; private set; } = remaining;

    public List<AiCallTicket> Acquired { get; } = [];

    public List<AiCallTicket> Refunded { get; } = [];

    public bool TryAcquire(out AiCallTicket ticket)
    {
        ticket = default;
        if (Remaining <= 0)
            return false;
        Remaining--;
        ticket = new AiCallTicket(++_next);
        Acquired.Add(ticket);
        return true;
    }

    // Like the real budget, a refund must name a call this budget handed out and not given back yet.
    public void Refund(AiCallTicket ticket)
    {
        if (!Acquired.Contains(ticket))
            throw new InvalidOperationException($"Refund of a ticket never acquired: {ticket}");
        if (Refunded.Contains(ticket))
            throw new InvalidOperationException($"Ticket refunded twice: {ticket}");
        Refunded.Add(ticket);
        Remaining++;
    }
}

internal sealed class FakeAdvisor : IVisionAdvisor
{
    public Func<VisionAdviceRequest, CancellationToken, Task<VisionAdvice>> Answer { get; set; }
        = (_, _) => Task.FromResult(Resolved(new AgentAction { Kind = AgentActionKind.Tap, X = 0.5, Y = 0.25 }));

    public int Calls { get; private set; }

    public VisionAdviceRequest? LastRequest { get; private set; }

    public string Name => "fake";

    public static VisionAdvice Resolved(params AgentAction[] actions)
        => new() { Status = VisionAdviceStatus.Resolved, AdvisorName = "fake", Actions = actions, Explanation = "why" };

    public Task<VisionAdvice> AdviseAsync(VisionAdviceRequest request, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastRequest = request;
        return Answer(request, cancellationToken);
    }
}

public sealed class AgentStuckHandlerTests : IDisposable
{
    private readonly Frame _frame = new(new Bitmap(20, 10), "dev");
    private readonly InMemorySituationStore _store = new();
    private readonly FakeAdvisor _advisor = new();
    private readonly FakeBudget _budget = new(3);

    public void Dispose() => _frame.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AgentStuckHandler CreateHandler(IVisionAdvisor? advisor = null, bool noAdvisor = false)
        => new(new FakeEmbedder(), _store, noAdvisor ? null : advisor ?? _advisor);

    private StuckContext CreateContext(Frame? frame = null, bool noFrame = false) => new()
    {
        SessionId = "s1",
        DeviceKey = "dev",
        ProjectName = "proj",
        Revision = 1,
        Reason = StuckReason.NoProgress,
        Message = "no progress",
        Module = "Main",
        NodeId = "battle",
        NodeType = "find",
        CallStack = ["Main"],
        Frame = noFrame ? null : frame ?? _frame,
        RecentSteps = [],
        Variables = new Dictionary<string, object?>(),
        AiBudget = _budget,
        AvailableNodes = ["battle", "home"],
    };

    private Task SaveApprovedAsync(params AgentAction[] actions) => SaveApprovedInAsync("Main", actions);

    private async Task SaveApprovedInAsync(string? module, params AgentAction[] actions)
        => await _store.SaveAsync(new SituationRecord
        {
            Id = Guid.NewGuid(),
            Embedding = FakeEmbedder.Vector,
            Context = new SituationContext { ProjectId = "proj", ModuleId = module, ScreenWidth = 20, ScreenHeight = 10 },
            Actions = actions,
            Source = SituationSource.Human,
            Status = SituationStatus.Approved,
        }, Token);

    [Fact]
    public async Task NewAdvice_TakesOneCall_KeepsNormalizedPoints_AndSendsContext()
    {
        _advisor.Answer = (_, _) => Task.FromResult(FakeAdvisor.Resolved(
            new AgentAction { Kind = AgentActionKind.Tap, X = 0.5, Y = 0.25 },
            new AgentAction { Kind = AgentActionKind.Swipe, X = -0.5, Y = 0.1, X2 = 1.5, Y2 = 0.9, DurationMs = 200 },
            new AgentAction { Kind = AgentActionKind.Key, Key = "escape" },
            new AgentAction { Kind = AgentActionKind.Wait, DurationMs = 100 }));

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Retry, resolution.Kind);
        Assert.Equal(4, resolution.Actions.Count);
        Assert.Equal(ReplayAction.Tap(0.5, 0.25), resolution.Actions[0]);
        Assert.Equal(ReplayAction.Swipe(0, 0.1, 1, 0.9, TimeSpan.FromMilliseconds(200)), resolution.Actions[1]);
        Assert.Equal(ReplayAction.Press(DeviceKey.Escape), resolution.Actions[2]);
        Assert.Equal(ReplayAction.Wait(TimeSpan.FromMilliseconds(100)), resolution.Actions[3]);
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
        Assert.IsType<Guid>(resolution.Tag);
        Assert.True(AgentStuckHandler.TryGetSituationId(resolution, out Guid id));
        Assert.Equal(resolution.Tag, id);
        Assert.NotNull(await _store.GetAsync(id, Token));
        VisionAdviceRequest request = Assert.IsType<VisionAdviceRequest>(_advisor.LastRequest);
        Assert.Equal(20, request.Context.ScreenWidth);
        Assert.Equal("Main", request.Context.ModuleId);
        Assert.Equal(["battle", "home"], request.AvailableNodes);
        Assert.False(request.ImagePng.IsEmpty);
    }

    [Fact]
    public async Task NewAdvice_SavesItsScreenUnderTheRunningProjectFolder_OverTheOption()
    {
        string root = Path.Combine(Path.GetTempPath(), "agk-adapter-" + Guid.NewGuid().ToString("N"));
        string running = Path.Combine(root, "running");
        string fallback = Path.Combine(root, "fallback");
        try
        {
            AgentStuckHandler handler = new(new FakeEmbedder(), _store, _advisor, new StuckResolverOptions { ProjectDirectory = fallback });

            StuckResolution first = await handler.HandleAsync(CreateContext() with { ProjectDirectory = running }, Token);
            InMemorySituationStore otherStore = new();
            AgentStuckHandler second = new(new FakeEmbedder(), otherStore, _advisor, new StuckResolverOptions { ProjectDirectory = fallback });
            StuckResolution next = await second.HandleAsync(CreateContext(), Token);

            Assert.True(AgentStuckHandler.TryGetSituationId(first, out Guid firstId));
            Assert.True(AgentStuckHandler.TryGetSituationId(next, out Guid nextId));
            Assert.True(File.Exists(Path.Combine(running, "situations", firstId.ToString("N") + ".png")));
            Assert.True(File.Exists(Path.Combine(fallback, "situations", nextId.ToString("N") + ".png")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task StoredPattern_IsReplayedWithoutTakingQuota()
    {
        await SaveApprovedAsync(new AgentAction { Kind = AgentActionKind.Back });

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Retry, resolution.Kind);
        Assert.Equal([ReplayAction.Back()], resolution.Actions);
        Assert.Equal(0, _advisor.Calls);
        Assert.Empty(_budget.Acquired);
    }

    [Fact]
    public async Task StuckInProjectGraph_DoesNotReplayPatternOfAModule()
    {
        // "home" exists in both graphs: a module pattern must not jump the project graph to its own "home".
        await SaveApprovedInAsync("Main", new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" });

        StuckResolution resolution = await CreateHandler(noAdvisor: true).HandleAsync(CreateContext() with { Module = null }, Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
    }

    [Fact]
    public async Task StuckInProjectGraph_ReplaysPatternOfTheProjectGraph()
    {
        await SaveApprovedInAsync(null, new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" });

        StuckResolution resolution = await CreateHandler(noAdvisor: true).HandleAsync(CreateContext() with { Module = null }, Token);

        Assert.Equal(RuntimeKind.JumpTo, resolution.Kind);
        Assert.Equal("home", resolution.NodeId);
    }

    [Fact]
    public async Task PatternOfAnotherModule_KeepsDeviceActions_ButDropsItsJump()
    {
        await SaveApprovedInAsync("Shop",
            new AgentAction { Kind = AgentActionKind.Back },
            new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" });
        AgentStuckHandler handler = new(new FakeEmbedder(), _store, null, new StuckResolverOptions { MatchModule = false });

        StuckResolution resolution = await handler.HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Retry, resolution.Kind);
        Assert.Equal([ReplayAction.Back()], resolution.Actions);
    }

    [Fact]
    public async Task PatternOfAModuleDifferingOnlyInCase_IsAnotherModule_AndDropsItsJump()
    {
        // Module names are compared exactly, as the store does: "main" is not "Main".
        await SaveApprovedInAsync("main",
            new AgentAction { Kind = AgentActionKind.Back },
            new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" });
        AgentStuckHandler handler = new(new FakeEmbedder(), _store, null, new StuckResolverOptions { MatchModule = false });

        StuckResolution resolution = await handler.HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Retry, resolution.Kind);
        Assert.Equal([ReplayAction.Back()], resolution.Actions);
    }

    [Fact]
    public async Task ValidJump_BecomesJumpTo_WithActionsBefore_AndDropsActionsAfter()
    {
        _advisor.Answer = (_, _) => Task.FromResult(FakeAdvisor.Resolved(
            new AgentAction { Kind = AgentActionKind.Back },
            new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" },
            new AgentAction { Kind = AgentActionKind.Home }));

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.JumpTo, resolution.Kind);
        Assert.Null(resolution.Module);
        Assert.Equal("home", resolution.NodeId);
        Assert.Equal([ReplayAction.Back()], resolution.Actions);
    }

    [Fact]
    public async Task UnknownJump_IsDropped_AndNothingLeftIsUnresolved()
    {
        _advisor.Answer = (_, _) => Task.FromResult(FakeAdvisor.Resolved(new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "nowhere" }));

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        // The advisor answered (gave no usable action): the call happened and stays counted.
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task QuotaSpent_DoesNotCallAdvisor()
    {
        FakeBudget empty = new(0);
        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext() with { AiBudget = empty }, Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Equal(0, _advisor.Calls);
    }

    [Fact]
    public async Task AdvisorFailedBeforeTheModel_RefundsTheCall()
    {
        _advisor.Answer = (_, _) => Task.FromResult(VisionAdvice.Failed("fake", "http 500", reachedModel: false));

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Equal(_budget.Acquired, _budget.Refunded);
        Assert.Equal(3, _budget.Remaining);
    }

    [Fact]
    public async Task AdvisorFailedAfterTheModelRan_KeepsTheCallCounted()
    {
        // Refusal, cut answer, broken JSON, CLI error after running: the model was called (and billed).
        _advisor.Answer = (_, _) => Task.FromResult(VisionAdvice.Failed("fake", "refusal", reachedModel: true));

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
        Assert.Equal(2, _budget.Remaining);
    }

    [Fact]
    public async Task GaveUp_KeepsTheCallCounted()
    {
        _advisor.Answer = (_, _) => Task.FromResult(new VisionAdvice { Status = VisionAdviceStatus.GaveUp, AdvisorName = "fake", Explanation = "no idea" });

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task CancelledAfterTheAdvisorAnswered_KeepsTheCallCounted_AndThrows()
    {
        using CancellationTokenSource cts = new();
        CancellingStore store = new(cts);
        AgentStuckHandler handler = new(new FakeEmbedder(), store, _advisor);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.HandleAsync(CreateContext(), cts.Token));

        Assert.Equal(1, _advisor.Calls);
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public void Quota_RefundsItsOwnTicketOnce()
    {
        RuntimeBudgetQuota quota = new(_budget);
        Assert.True(quota.TryAcquire("dev", out _));
        Assert.False(quota.TryAcquire("dev", out _));

        Assert.True(quota.Refund());
        Assert.False(quota.Refund());

        AiCallTicket ticket = Assert.Single(_budget.Acquired);
        Assert.Equal([ticket], _budget.Refunded);
    }

    [Fact]
    public void Quota_NeverRefundsOnceTheModelWasReached()
    {
        RuntimeBudgetQuota quota = new(_budget);
        Assert.True(quota.TryAcquire("dev", out _));
        quota.MarkReachedModel();

        Assert.False(quota.Refund());
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task AdvisorThrows_KeepsTheCallCounted_AndIsUnresolved()
    {
        // The request was handed over: the model may have run (and billed) before the advisor failed.
        _advisor.Answer = (_, _) => throw new InvalidOperationException("boom");

        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task FailureBeforeTheRequestIsSent_Refunds()
    {
        RuntimeBudgetQuota quota = new(_budget);
        Assert.True(quota.TryAcquire("dev", out _));
        QuotaTrackingAdvisor advisor = new(_advisor, quota);
        _advisor.Answer = (_, _) => Task.FromResult(VisionAdvice.Failed("fake", "http 500", reachedModel: false));

        await advisor.AdviseAsync(new VisionAdviceRequest { ImagePng = Array.Empty<byte>(), Context = new SituationContext { ProjectId = "proj", ScreenWidth = 20, ScreenHeight = 10 } }, Token);

        Assert.False(quota.ReachedModel);
        Assert.True(quota.Refund());
        Assert.Equal(_budget.Acquired, _budget.Refunded);
    }

    [Fact]
    public async Task CancelledWhileTheAdvisorRuns_KeepsTheCallCounted_AndThrows()
    {
        using CancellationTokenSource cts = new();
        _advisor.Answer = async (_, token) =>
        {
            cts.Cancel();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("unreachable");
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateHandler().HandleAsync(CreateContext(), cts.Token));

        // The request was already sent: the model may bill it, so the call is not given back.
        Assert.Single(_budget.Acquired);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task NoFrame_IsUnresolvedWithoutAnyCall()
    {
        StuckResolution resolution = await CreateHandler().HandleAsync(CreateContext(noFrame: true), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Equal(0, _advisor.Calls);
        Assert.Empty(_budget.Acquired);
    }

    [Fact]
    public async Task NoAdvisor_NoPattern_IsUnresolved()
    {
        StuckResolution resolution = await CreateHandler(noAdvisor: true).HandleAsync(CreateContext(), Token);

        Assert.Equal(RuntimeKind.Unresolved, resolution.Kind);
        Assert.Empty(_budget.Acquired);
    }

    [Fact]
    public void Extension_ReplacesOnlyTheStuckHandler()
    {
        RuntimeServices services = new();
        RuntimeServices updated = services.WithAgentStuckHandler(new FakeEmbedder(), _store, _advisor);

        Assert.IsType<AgentStuckHandler>(updated.StuckHandler);
        Assert.Same(services.AiLimiter, updated.AiLimiter);
    }
}

/// <summary>Store whose save cancels the stuck call (the advisor has already answered by then).</summary>
internal sealed class CancellingStore(CancellationTokenSource cts) : ISituationStore
{
    private readonly InMemorySituationStore _inner = new();

    public Task SaveAsync(SituationRecord record, CancellationToken cancellationToken = default)
    {
        cts.Cancel();
        cancellationToken.ThrowIfCancellationRequested();
        return _inner.SaveAsync(record, cancellationToken);
    }

    public Task<SituationRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) => _inner.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationMatch>> SearchAsync(SituationQuery query, CancellationToken cancellationToken = default) => _inner.SearchAsync(query, cancellationToken);

    public Task<SituationRecord?> RecordOutcomeAsync(Guid id, bool succeeded, CancellationToken cancellationToken = default) => _inner.RecordOutcomeAsync(id, succeeded, cancellationToken);

    public Task SetStatusAsync(Guid id, SituationStatus status, CancellationToken cancellationToken = default) => _inner.SetStatusAsync(id, status, cancellationToken);

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) => _inner.DeleteAsync(id, cancellationToken);

    public Task<IReadOnlyList<SituationRecord>> ListAsync(string projectId, SituationStatus? status = null, CancellationToken cancellationToken = default)
        => _inner.ListAsync(projectId, status, cancellationToken);
}

public sealed class AgentActionConverterTests
{
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFinitePoint_IsDropped(double x)
        => Assert.Null(AgentActionConverter.ToReplayAction(new AgentAction { Kind = AgentActionKind.Tap, X = x, Y = 0.5 }));

    [Fact]
    public void Clamps_AndDefaultsSwipeDuration()
    {
        Assert.Equal(ReplayAction.Tap(1, 0), AgentActionConverter.ToReplayAction(new AgentAction { Kind = AgentActionKind.Tap, X = 2, Y = -1 }));
        Assert.Equal(ReplayAction.Swipe(0, 0, 1, 1, AgentActionConverter.DefaultSwipeDuration),
            AgentActionConverter.ToReplayAction(new AgentAction { Kind = AgentActionKind.Swipe, X = 0, Y = 0, X2 = 1, Y2 = 1 }));
    }

    [Theory]
    [InlineData("Power")]
    [InlineData("NotAKey")]
    [InlineData("12345")]
    public void BadKey_IsDropped(string key)
        => Assert.Null(AgentActionConverter.ToReplayAction(new AgentAction { Kind = AgentActionKind.Key, Key = key }));

    [Fact]
    public void JumpWithoutNodeList_IsDropped()
    {
        StuckResolution? resolution = AgentActionConverter.ToResolution(
            [new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" }], null, null, NullLogger.Instance);
        Assert.Null(resolution);
    }
}
