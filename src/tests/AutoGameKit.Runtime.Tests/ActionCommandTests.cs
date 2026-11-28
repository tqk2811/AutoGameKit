using System.Drawing;
using System.Text.Json;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

public class ActionCommandTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Actions_ReachTheDevice_WithInterpolatedText()
    {
        FakeDevice device = new();
        ProjectModel template = Project(GraphModel.Empty) with
        {
            Variables = [new VariableDefinition { Name = "user", Type = VariableType.String, Default = JsonValues.From("bob") }],
        };

        (RunResult result, _) = await NodeRunner.RunAsync(
            [
                Node("tap", "action.tap", ("point", new { x = 1, y = 2 })),
                Node("hold", "action.longPress", ("point", new { x = 3, y = 4 }), ("durationMs", 700)),
                Node("swipe", "action.swipe", ("from", new { x = 0, y = 0 }), ("to", new { x = 9, y = 9 })),
                Node("key", "action.key", ("key", "Enter")),
                Node("type", "action.inputText", ("text", "hi ${user}")),
                Node("back", "action.back"),
                Node("home", "action.home"),
            ],
            ["next"], device, template: template);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(["tap 1,2", "longpress 3,4 700", "swipe 0,0 9,9 300", "key Enter", "text hi bob", "back", "home"], device.Actions);
    }

    [Fact]
    public async Task Points_AreRescaledFromTheProjectResolution()
    {
        FakeDevice device = new(screenSize: new Size(200, 100));
        ProjectModel template = Project(GraphModel.Empty) with
        {
            Settings = Project(GraphModel.Empty).Settings.Add("resolution", JsonValues.Parse("""{"width":100,"height":50}""")),
        };

        await NodeRunner.RunAsync([Node("tap", "action.tap", ("point", new { x = 10, y = 20 }))], ["next"], device, template: template);

        Assert.Equal(["tap 20,40"], device.Actions);
    }

    [Fact]
    public async Task TapResult_TapsTheFoundMatch_OrTakesNotFound()
    {
        FakeMatcher matcher = new();
        matcher.Show("btn.png", new Rectangle(10, 10, 10, 10), new Rectangle(50, 20, 10, 10));
        FakeDevice device = new();
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };
        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("find", "recognition.findAllImages", ("template", "btn.png"), ("variable", "hits")),
                Node("tap", "action.tapResult", ("variable", "hits"), ("index", 1), ("offsetX", 2)),
                Node("miss", "action.tapResult", ("variable", "hits"), ("index", 5)),
                Node("ok", "flow.return", ("result", "success")),
                Node("ko", "flow.return", ("result", "failure")),
            ],
            Edge("in", "next", "find"), Edge("find", "found", "tap"), Edge("find", "notFound", "ko"), Edge("tap", "next", "miss"),
            Edge("tap", "notFound", "ko"), Edge("miss", "next", "ko"), Edge("miss", "notFound", "ok"));
        RunSession session = new(Compile(WithMain(main) with { Variables = [new VariableDefinition { Name = "hits" }] }), device, Catalog.Executors, services);

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Equal(["tap 57,25"], device.Actions);
        Assert.Contains(session.History.Snapshot(), x => x.NodeId == "miss" && x.Branch == "notFound");
    }

    [Fact]
    public async Task TapResult_RescalesTheOffset_ButNotTheFoundPoint()
    {
        FakeMatcher matcher = new();
        matcher.Show("btn.png", new Rectangle(50, 20, 10, 10));
        FakeDevice device = new(screenSize: new Size(200, 100));
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };
        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("find", "recognition.findImage", ("template", "btn.png"), ("variable", "hit")),
                Node("tap", "action.tapResult", ("variable", "hit"), ("offsetX", 2), ("offsetY", -1)),
                Node("ok", "flow.return", ("result", "success")),
                Node("ko", "flow.return", ("result", "failure")),
            ],
            Edge("in", "next", "find"), Edge("find", "found", "tap"), Edge("find", "notFound", "ko"), Edge("tap", "next", "ok"), Edge("tap", "notFound", "ko"));
        ProjectModel project = WithMain(main) with
        {
            Variables = [new VariableDefinition { Name = "hit" }],
            Settings = Project(GraphModel.Empty).Settings.Add("resolution", JsonValues.Parse("""{"width":100,"height":50}""")),
        };

        RunResult result = await new RunSession(Compile(project), device, Catalog.Executors, services).RunAsync(Token);

        Assert.Equal("done", result.Result);

        // Center (55, 25) is already device pixels; the offset (2, -1) on 100x50 is (4, -2) on 200x100.
        Assert.Equal(["tap 59,23"], device.Actions);
    }

    [Fact]
    public async Task IsAppRunning_OnANonAndroidDevice_TakesFailure()
    {
        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("check", "app.isRunning", ("package", "com.game")),
                Node("yes", "flow.return", ("result", "success")),
                Node("no", "flow.return", ("result", "success")),
                Node("ko", "flow.return", ("result", "failure")),
            ],
            Edge("in", "next", "check"), Edge("check", "true", "yes"), Edge("check", "false", "no"), Edge("check", "failure", "ko"));
        RunSession session = new(Compile(WithMain(main)), new FakeWindowDevice(), Catalog.Executors);

        RunResult result = await session.RunAsync(Token);

        Assert.Equal(SessionState.Completed, result.State);
        Assert.Contains(session.History.Snapshot(), x => x.NodeId == "check" && x.Branch == "failure" && x.Error is null);
    }

    [Fact]
    public async Task Apps_OpenCheckClose()
    {
        FakeDevice device = new();

        (RunResult result, _) = await NodeRunner.RunAsync(
            [
                Node("open", "app.open", ("package", "com.game")),
            ],
            ["success", "failure"], device);
        (RunResult running, _) = await NodeRunner.RunAsync([Node("check", "app.isRunning", ("package", "com.game"))], ["true", "false"], device);
        await NodeRunner.RunAsync([Node("close", "app.close", ("package", "com.game"))], ["success", "failure"], device);
        (RunResult stopped, _) = await NodeRunner.RunAsync([Node("check", "app.isRunning", ("package", "com.game"))], ["true", "false"], device);

        Assert.Equal("success", result.Result);
        Assert.Equal("true", running.Result);
        Assert.Equal("false", stopped.Result);
        Assert.Equal(["start com.game", "stop com.game"], device.Actions);
    }

    [Fact]
    public async Task AskAi_FollowsTheAnswer_UsesTheQuota_AndFailsWithoutAdvisor()
    {
        RecordingAdvisor advisor = new(new AiAdvice { Choice = "yes", Answer = "Popup present" });
        AiCallLimiter limiter = new(callsPerHour: 1);
        RuntimeServices services = new() { AiAdvisor = advisor, AiLimiter = limiter };
        ProjectModel template = Project(GraphModel.Empty) with { Variables = [new VariableDefinition { Name = "answer" }, new VariableDefinition { Name = "what", Default = JsonValues.From("popup") }] };
        GraphNode ask = Node("ask", "ai.ask", ("question", "Is there a ${what}?"), ("choices", "yes, no"), ("variable", "answer"));

        (RunResult first, RunSession session) = await NodeRunner.RunAsync([ask], ["yes", "no", "failure"], services: services, template: template);
        (RunResult overQuota, _) = await NodeRunner.RunAsync([ask], ["yes", "no", "failure"], services: services, template: template);
        (RunResult noAdvisor, _) = await NodeRunner.RunAsync([ask], ["yes", "no", "failure"], template: template);

        Assert.Equal("yes", first.Result);
        Assert.Equal("Popup present", session.Variables.Get("answer"));
        AiQuestion question = Assert.Single(advisor.Questions);
        Assert.Equal("Is there a popup?", question.Question);
        Assert.Equal(["yes", "no"], question.Choices);
        Assert.True(advisor.HadFrame);
        Assert.Equal("failure", overQuota.Result);
        Assert.Single(advisor.Questions);
        Assert.Equal("failure", noAdvisor.Result);
    }

    [Fact]
    public async Task ScreenChanges_AreProgress_SoALongLoopIsNotStuck_ButAStaticScreenIs()
    {
        static GraphModel TapLoop() => Flow(
            [
                Node("in", "flow.entry"),
                Node("look", "test.branch", ("capture", true)),
                Node("tap", "action.tap", ("point", new { x = 1, y = 2 })),
                Node("count", "data.increment", ("variable", "n")),
                Node("more", "control.if", ("condition", "n < 30")),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "look"), Edge("look", "next", "tap"), Edge("tap", "next", "count"), Edge("count", "next", "more"),
            Edge("more", "true", "look"), Edge("more", "false", "ok"));
        ProjectModel project = WithMain(TapLoop()) with { Variables = [new VariableDefinition { Name = "n", Type = VariableType.Integer, Default = JsonSerializer.SerializeToElement(0) }] };
        RunOptions options = new() { MaxCycleRepeats = 3 };

        FakeDevice changing = new();
        int taps = 0;
        changing.OnTap = _ => changing.ScreenColor = (++taps % 2 == 0) ? Color.White : Color.Black;
        RunResult moving = await new RunSession(Compile(project), changing, Catalog.Executors, options: options).RunAsync(Token);
        RunResult frozen = await new RunSession(Compile(project), new FakeDevice(), Catalog.Executors, options: options).RunAsync(Token);

        Assert.Equal(SessionState.Completed, moving.State);
        Assert.Equal(30, taps);
        Assert.Equal(SessionState.Stuck, frozen.State);
    }

    [Fact]
    public async Task AskAi_WithoutAdvisor_DoesNotUseTheQuota()
    {
        AiCallLimiter limiter = new(callsPerHour: 1);
        RuntimeServices services = new() { AiLimiter = limiter };
        GraphNode ask = Node("ask", "ai.ask", ("question", "?"), ("choices", "yes"));

        (RunResult result, RunSession session) = await NodeRunner.RunAsync([ask], ["yes", "failure"], services: services);

        Assert.Equal("failure", result.Result);
        Assert.Equal(1, limiter.GetBudget(session.DeviceKey).Remaining);
    }

    [Fact]
    public async Task AskAi_AdvisorThatThrows_GivesTheCallBack()
    {
        AiCallLimiter limiter = new(callsPerHour: 1);
        RuntimeServices services = new() { AiLimiter = limiter, AiAdvisor = new ThrowingAdvisor() };
        GraphNode ask = Node("ask", "ai.ask", ("question", "?"), ("choices", "yes"));

        (RunResult result, RunSession session) = await NodeRunner.RunAsync([ask], ["yes", "failure"], services: services);

        Assert.Equal("failure", result.Result);
        Assert.Contains(session.History.Snapshot(), x => x.NodeId == "ask" && x.Error == "model down");
        Assert.Equal(1, limiter.GetBudget(session.DeviceKey).Remaining);
    }

    [Fact]
    public void AiBudget_Refund_GivesBackItsOwnCall_Once()
    {
        AiCallLimiter limiter = new(callsPerHour: 2);
        Interfaces.IAiCallBudget budget = limiter.GetBudget("a");

        budget.Refund(default);
        Assert.Equal(2, budget.Remaining);
        Assert.True(budget.TryAcquire(out AiCallTicket first));
        Assert.True(budget.TryAcquire(out _));
        budget.Refund(first);
        budget.Refund(first);
        Assert.Equal(1, budget.Remaining);
        Assert.True(budget.TryAcquire(out _));
        Assert.False(budget.TryAcquire(out _));
    }

    [Fact]
    public void AiBudget_RefundOfACallAlreadyOutOfTheWindow_DoesNotGiveBackANewerCall()
    {
        FakeTimeProvider time = new();
        AiCallLimiter limiter = new(callsPerHour: 2, time);
        Interfaces.IAiCallBudget budget = limiter.GetBudget("a");

        Assert.True(budget.TryAcquire(out AiCallTicket old)); // old call, refunded late
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.True(budget.TryAcquire(out _)); // newer call that did reach a model
        time.Advance(TimeSpan.FromMinutes(31));
        budget.Refund(old);

        Assert.Equal(1, budget.Remaining);
    }

    private sealed class ThrowingAdvisor : IAiAdvisor
    {
        public Task<AiAdvice> AskAsync(AiQuestion question, CancellationToken cancellationToken) => throw new InvalidOperationException("model down");
    }

    private sealed class RecordingAdvisor(AiAdvice advice) : IAiAdvisor
    {
        public List<AiQuestion> Questions { get; } = [];

        public bool HadFrame { get; private set; }

        public Task<AiAdvice> AskAsync(AiQuestion question, CancellationToken cancellationToken)
        {
            HadFrame |= question.Frame is not null;
            Questions.Add(question);
            return Task.FromResult(advice);
        }
    }
}
