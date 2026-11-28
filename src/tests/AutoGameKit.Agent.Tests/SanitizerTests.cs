using AutoGameKit.Agent.Actions;
using AutoGameKit.Agent.Advisors;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Device.Enums;

namespace AutoGameKit.Agent.Tests;

public sealed class AgentActionSanitizerTests
{
    private static readonly string[] Nodes = ["home", "shop"];

    private static string Answer(params string[] actions) => """{"status":"resolved","explanation":"x","actions":[""" + string.Join(",", actions) + "]}";

    private static string Action(string kind, string fields = "") => "{\"kind\":\"" + kind + "\"" + (fields.Length > 0 ? "," + fields : "") + "}";

    [Fact]
    public void Parse_KeepsAtMostMaxActions()
    {
        string answer = Answer(Enumerable.Range(0, 25).Select(_ => Action("back")).ToArray());
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal(10, advice.Actions.Count);
    }

    [Fact]
    public void Parse_TotalWaitIsCappedAt30Seconds()
    {
        string answer = Answer(Action("wait", "\"duration_ms\":20000"), Action("wait", "\"duration_ms\":20000"), Action("wait", "\"duration_ms\":20000"), Action("back"));
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal([20_000, 10_000], advice.Actions.Where(x => x.Kind == AgentActionKind.Wait).Select(x => x.DurationMs!.Value).ToArray());
        Assert.Equal(AgentActionKind.Back, advice.Actions[^1].Kind);
    }

    [Fact]
    public void Parse_DropsJumpToNodeOutsideAvailableNodes()
    {
        string answer = Answer(Action("jump_to_node", "\"node_id\":\"secret_admin\""), Action("jump_to_node", "\"node_id\":\"home\""));
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal([new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" }], advice.Actions);
    }

    [Fact]
    public void Parse_KeyMustBeAKitKey_PowerRefused()
    {
        string answer = Answer(Action("key", "\"key\":\"rm -rf\""), Action("key", "\"key\":\"power\""), Action("key", "\"key\":\"escape\""));
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal([new AgentAction { Kind = AgentActionKind.Key, Key = "Escape" }], advice.Actions);
    }

    [Fact]
    public void Parse_TextLongerThan100CharsDropped()
    {
        string answer = Answer(Action("text", "\"text\":\"" + new string('a', 101) + "\""), Action("text", "\"text\":\"" + new string('b', 100) + "\""));
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal(new string('b', 100), Assert.Single(advice.Actions).Text);
    }

    [Fact]
    public void Parse_ExplanationCutTo1000Chars()
    {
        string answer = "{\"status\":\"give_up\",\"explanation\":\"" + new string('e', 5000) + "\",\"actions\":[]}";
        VisionAdvice advice = AdviceResponseParser.Parse("t", answer, AdvisorTestData.Request());
        Assert.Equal(1000, advice.Explanation!.Length);
    }

    [Fact]
    public void Sanitize_StoredPattern_ClampsAndDropsNonFinite()
    {
        IReadOnlyList<AgentAction> clean = AgentActionSanitizer.Default.Sanitize(
            [
                new AgentAction { Kind = AgentActionKind.Tap, X = 3, Y = -1 },
                new AgentAction { Kind = AgentActionKind.Tap, X = double.NaN, Y = 0.5 },
                new AgentAction { Kind = AgentActionKind.Swipe, X = 0, Y = 0, X2 = 1, Y2 = 1, DurationMs = 600_000 },
                new AgentAction { Kind = (AgentActionKind)99 },
            ],
            Nodes);

        Assert.Equal(
            [
                new AgentAction { Kind = AgentActionKind.Tap, X = 1, Y = 0 },
                new AgentAction { Kind = AgentActionKind.Swipe, X = 0, Y = 0, X2 = 1, Y2 = 1, DurationMs = 5000 },
            ],
            clean);
    }

    [Fact]
    public void AllowedKeys_AreDeviceKeysWithoutPower()
    {
        foreach (DeviceKey key in Enum.GetValues<DeviceKey>())
            Assert.Equal(key != DeviceKey.Power, AgentActionSanitizer.AllowedKeys.Contains(key.ToString()));
    }
}

public sealed class TempImageFolderTests
{
    [Fact]
    public void New_DeletesOwnFoldersOlderThanAnHour_KeepsOthers()
    {
        string root = Path.Combine(Path.GetTempPath(), "agk-tmpimg", Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string stale = Path.Combine(root, Guid.NewGuid().ToString("N"));
            string fresh = Path.Combine(root, Guid.NewGuid().ToString("N"));
            string foreign = Path.Combine(root, "not-ours");
            foreach (string dir in new[] { stale, fresh, foreign })
                Directory.CreateDirectory(dir);
            Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));
            Directory.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddHours(-2));

            using (var folder = new TempImageFolder(root, new byte[] { 1, 2, 3 }))
            {
                Assert.True(File.Exists(folder.ImagePath));
                Assert.False(Directory.Exists(stale));
                Assert.True(Directory.Exists(fresh));
                Assert.True(Directory.Exists(foreign));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Dispose_RetriesWhileTheImageIsBrieflyLocked()
    {
        string root = Path.Combine(Path.GetTempPath(), "agk-tmpimg", Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var folder = new TempImageFolder(root, new byte[] { 1, 2, 3 });
            var stream = new FileStream(folder.ImagePath, FileMode.Open, FileAccess.Read, FileShare.None);
            Task release = Task.Delay(150, TestContext.Current.CancellationToken).ContinueWith(_ => stream.Dispose(), TaskScheduler.Default);

            folder.Dispose();
            await release;

            Assert.False(Directory.Exists(folder.Directory));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
