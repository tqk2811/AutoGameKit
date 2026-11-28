using System.Drawing;
using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Tests.Fakes;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Models;
using static AutoGameKit.Runtime.Tests.Fakes.Projects;

namespace AutoGameKit.Runtime.Tests;

public class RecognitionCommandTests
{
    private static readonly string[] _foundOrNot = ["found", "notFound"];

    [Fact]
    public async Task FindImage_StoresTheMatch_AndPassesTheTemplateOptions()
    {
        FakeMatcher matcher = new();
        matcher.Show("gift.png", new Rectangle(10, 10, 20, 20));
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };

        (RunResult result, RunSession session) = await NodeRunner.RunAsync(
            [Node("find", "recognition.findImage", ("template", "gift.png"), ("threshold", 0.8), ("grayscale", true),
                ("region", new { x = 0, y = 0, width = 50, height = 40 }), ("variable", "hit"))],
            _foundOrNot, services: services,
            template: Project(GraphModel.Empty) with { Variables = [new VariableDefinition { Name = "hit" }] });

        Assert.Equal("found", result.Result);
        Assert.Equal(new Point(20, 20), Assert.IsType<MatchResult>(session.Variables.Get("hit")).Center);
        TemplateImage request = Assert.Single(matcher.Requests);
        Assert.Equal(0.8, request.Threshold);
        Assert.True(request.Grayscale);
        Assert.Equal(new Rectangle(0, 0, 50, 40), request.SearchRegion);
    }

    [Fact]
    public async Task FindImage_PassesScaleModeAndCoarseFactor()
    {
        FakeMatcher matcher = new();
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };

        await NodeRunner.RunAsync(
            [Node("find", "recognition.findImage", ("template", "a.png"), ("scaleMode", "Stretch"), ("coarseFactor", 0.5))],
            _foundOrNot, services: services);
        await NodeRunner.RunAsync([Node("find", "recognition.findImage", ("template", "b.png"))], _foundOrNot, services: services);

        TemplateImage[] requests = [.. matcher.Requests];
        Assert.Equal(Vision.Enums.ScaleMode.Stretch, requests[0].ScaleMode);
        Assert.Equal(0.5, requests[0].CoarseFactor);
        Assert.Equal(Vision.Enums.ScaleMode.Uniform, requests[1].ScaleMode);
        Assert.Null(requests[1].CoarseFactor);
    }

    [Theory]
    [InlineData("scaleMode", "sideways")]
    [InlineData("coarseFactor", 1.5)]
    [InlineData("coarseFactor", 0)]
    public void TemplateOptions_OutOfRange_AreReported(string parameter, object value)
    {
        ProjectModel project = WithMain(Flow(
            [Node("in", "flow.entry"), Node("find", "recognition.waitImage", ("template", "a.png"), (parameter, value))],
            Edge("in", "next", "find")));

        Graph.Validation.Models.ValidationReport report = new Graph.Validation.GraphValidator(Catalog.Commands).Validate(project);

        Assert.Contains(report.Issues, x => x.NodeId == "find" && x.Parameter == parameter);
    }

    [Fact]
    public async Task FindImage_NotFound_AndMissingMatcherFails()
    {
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = new FakeMatcher() } };
        (RunResult notFound, _) = await NodeRunner.RunAsync([Node("find", "recognition.findImage", ("template", "x.png"))], _foundOrNot, services: services);
        (RunResult noMatcher, RunSession session) = await NodeRunner.RunAsync([Node("find", "recognition.findImage", ("template", "x.png"))], _foundOrNot);

        Assert.Equal("notFound", notFound.Result);
        Assert.Equal(SessionState.Stuck, noMatcher.State);
        Assert.Contains(session.History.Snapshot(), x => x.Error?.Contains("template matcher") == true);
    }

    [Fact]
    public async Task SeveralRecognitions_ShareOneCapture_UntilAnActionInvalidatesIt()
    {
        FakeMatcher matcher = new();
        matcher.Show("a.png", new Rectangle(0, 0, 4, 4));
        FakeDevice device = new();
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };

        (RunResult result, _) = await NodeRunner.RunAsync(
            [
                Node("f1", "recognition.findAllImages", ("template", "a.png"), ("countVariable", "n")),
            ],
            _foundOrNot, device, services);
        Assert.Equal("found", result.Result);
        int afterOne = device.Captures;

        GraphModel main = Flow(
            [
                Node("in", "flow.entry"),
                Node("f1", "recognition.findImage", ("template", "a.png")),
                Node("f2", "recognition.findImage", ("template", "a.png")),
                Node("tap", "action.tap", ("point", new { x = 1, y = 1 })),
                Node("f3", "recognition.findImage", ("template", "a.png")),
                Node("ok", "flow.return", ("result", "success")),
            ],
            Edge("in", "next", "f1"), Edge("f1", "found", "f2"), Edge("f2", "found", "tap"), Edge("tap", "next", "f3"), Edge("f3", "found", "ok"));
        FakeDevice second = new();
        RunSession session = new(Compile(WithMain(main)), second, Catalog.Executors, services);
        RunResult run = await session.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, afterOne);
        Assert.Equal(SessionState.Completed, run.State);
        Assert.Equal(2, second.Captures);
    }

    [Fact]
    public async Task WaitImage_PollsUntilTheTemplateShows()
    {
        FakeMatcher matcher = new();
        FakeDevice device = new();
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher } };
        _ = Task.Run(async () =>
        {
            while (Volatile.Read(ref device.Captures) < 3)
                await Task.Delay(5);
            matcher.Show("late.png", new Rectangle(1, 1, 2, 2));
        }, TestContext.Current.CancellationToken);

        (RunResult result, _) = await NodeRunner.RunAsync(
            [Node("wait", "recognition.waitImage", ("template", "late.png"), ("timeoutMs", 10000), ("intervalMs", 10))],
            ["found", "timeout"], device, services);

        Assert.Equal("found", result.Result);
        Assert.True(device.Captures >= 3);
    }

    [Fact]
    public async Task WaitImage_Timeout_UnconnectedMeansStuck()
    {
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = new FakeMatcher() } };

        (RunResult connected, _) = await NodeRunner.RunAsync(
            [Node("wait", "recognition.waitImage", ("template", "never.png"), ("timeoutMs", 50), ("intervalMs", 10))],
            ["found", "timeout"], services: services);
        (RunResult unconnected, RunSession session) = await NodeRunner.RunAsync(
            [Node("wait", "recognition.waitImage", ("template", "never.png"), ("timeoutMs", 50), ("intervalMs", 10))],
            ["found"], services: services);

        Assert.Equal("timeout", connected.Result);
        Assert.Equal(SessionState.Stuck, unconnected.State);
        Assert.Contains(session.History.Snapshot(), x => x.Stuck?.StartsWith("UnconnectedBranch", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task RecognizeScreen_AndWaitScreen_UseScreensFromProjectSettings()
    {
        FakeMatcher matcher = new();
        matcher.Show("lobby.png", new Rectangle(0, 0, 5, 5));
        RuntimeServices services = new() { Vision = new VisionServices { Matcher = matcher, ScreenRecognizer = new ScreenRecognizer(matcher) } };
        ProjectModel template = Project(GraphModel.Empty) with
        {
            Settings = ImmutableSortedDictionary.Create<string, JsonElement>(StringComparer.Ordinal)
                .Add("screens", JsonValues.Parse("""{"lobby":["lobby.png"],"battle":["battle.png"]}""")),
            Variables = [new VariableDefinition { Name = "screen" }],
        };

        (RunResult recognized, RunSession session) = await NodeRunner.RunAsync(
            [Node("which", "recognition.recognizeScreen", ("variable", "screen"))], _foundOrNot, services: services, template: template);
        (RunResult battle, _) = await NodeRunner.RunAsync(
            [Node("which", "recognition.recognizeScreen", ("screens", "battle"))], _foundOrNot, services: services, template: template);
        (RunResult waited, _) = await NodeRunner.RunAsync(
            [Node("wait", "recognition.waitScreen", ("screen", "lobby"), ("timeoutMs", 100), ("intervalMs", 10))],
            ["found", "timeout"], services: services, template: template);

        Assert.Equal("found", recognized.Result);
        Assert.Equal("lobby", session.Variables.Get("screen"));
        Assert.Equal("notFound", battle.Result);
        Assert.Equal("found", waited.Result);
    }

    [Fact]
    public async Task PixelColor_ComparesTheScreenPixel()
    {
        FakeDevice device = new() { ScreenColor = Color.FromArgb(200, 10, 10) };
        RuntimeServices services = new() { Vision = new VisionServices { PixelColor = new PixelColorMatcher() } };

        (RunResult red, _) = await NodeRunner.RunAsync(
            [Node("px", "recognition.pixelColor", ("point", new { x = 5, y = 5 }), ("color", "#C80A0A"))], ["true", "false"], device, services);
        (RunResult blue, _) = await NodeRunner.RunAsync(
            [Node("px", "recognition.pixelColor", ("point", new { x = 5, y = 5 }), ("color", "#0000FF"), ("tolerance", 30))], ["true", "false"], device, services);

        Assert.Equal("true", red.Result);
        Assert.Equal("false", blue.Result);
    }

    [Fact]
    public void PixelColor_InvalidColor_IsABlockingValidationIssue()
    {
        ProjectModel project = WithMain(Flow(
            [Node("in", "flow.entry"), Node("px", "recognition.pixelColor", ("point", new { x = 1, y = 1 }), ("color", "red"))],
            Edge("in", "next", "px")));

        Assert.True(Snapshot(project).Report.HasBlocking);
    }

    [Fact]
    public async Task Ocr_StoresTheText_AndChecksContains()
    {
        RuntimeServices services = new() { Vision = new VisionServices { Ocr = new FakeOcr("  Gold: 1200 \n") } };
        ProjectModel template = Project(GraphModel.Empty) with
        {
            Variables = [new VariableDefinition { Name = "text" }, new VariableDefinition { Name = "word", Default = JsonValues.From("gold") }],
        };

        (RunResult found, RunSession session) = await NodeRunner.RunAsync(
            [Node("read", "recognition.ocr", ("variable", "text"), ("contains", "${word}"))], _foundOrNot, services: services, template: template);
        (RunResult missing, _) = await NodeRunner.RunAsync(
            [Node("read", "recognition.ocr", ("contains", "silver"))], _foundOrNot, services: services);

        Assert.Equal("found", found.Result);
        Assert.Equal("Gold: 1200", session.Variables.Get("text"));
        Assert.Equal("notFound", missing.Result);
    }
}
