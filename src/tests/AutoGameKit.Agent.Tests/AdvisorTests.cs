using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using AutoGameKit.Agent.Advisors;
using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Agent.Processes;

namespace AutoGameKit.Agent.Tests;

internal static class AdvisorTestData
{
    public static readonly SituationContext Context = new() { ProjectId = "p1", ModuleId = "login", NodeId = "n7", ScreenWidth = 1000, ScreenHeight = 500 };

    public static VisionAdviceRequest Request() => new()
    {
        ImagePng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 },
        Context = Context,
        Goal = "open the daily reward",
        RecentHistory = ["tap reward", "wait"],
        AvailableNodes = ["home"],
    };

    public const string ResolvedJson = """{"status":"resolved","explanation":"close the popup","actions":[{"kind":"tap","x":500,"y":100,"x2":null,"y2":null,"duration_ms":null,"key":null,"text":null,"node_id":null},{"kind":"jump_to_node","x":null,"y":null,"x2":null,"y2":null,"duration_ms":null,"key":null,"text":null,"node_id":"home"}]}""";
}

public sealed class AdviceResponseParserTests
{
    [Fact]
    public void Parse_FencedAnswer_NormalisesCoordinates()
    {
        VisionAdvice advice = AdviceResponseParser.Parse("t", "Sure:\n```json\n" + AdvisorTestData.ResolvedJson + "\n```", AdvisorTestData.Request());
        Assert.Equal(VisionAdviceStatus.Resolved, advice.Status);
        Assert.Equal("close the popup", advice.Explanation);
        Assert.Equal(new AgentAction { Kind = AgentActionKind.Tap, X = 0.5, Y = 0.2 }, advice.Actions[0]);
        Assert.Equal(new AgentAction { Kind = AgentActionKind.JumpToNode, NodeId = "home" }, advice.Actions[1]);
    }

    [Fact]
    public void Parse_GiveUp()
    {
        VisionAdvice advice = AdviceResponseParser.Parse("t", """{"status":"give_up","explanation":"payment screen","actions":[]}""", AdvisorTestData.Request());
        Assert.Equal(VisionAdviceStatus.GaveUp, advice.Status);
        Assert.Equal("payment screen", advice.Explanation);
    }

    [Theory]
    [InlineData("no json here")]
    [InlineData("{not json}")]
    [InlineData("""{"status":"maybe","actions":[]}""")]
    public void Parse_Garbage_Fails(string text)
        => Assert.Equal(VisionAdviceStatus.Failed, AdviceResponseParser.Parse("t", text, AdvisorTestData.Request()).Status);

    [Fact]
    public void Parse_DropsUnusableActions_ResolvedWithoutActionsBecomesGiveUp()
    {
        VisionAdvice advice = AdviceResponseParser.Parse("t", """{"status":"resolved","explanation":"x","actions":[{"kind":"tap","x":null,"y":3},{"kind":"fly"}]}""", AdvisorTestData.Request());
        Assert.Equal(VisionAdviceStatus.GaveUp, advice.Status);
    }

    [Fact]
    public void Parse_ClampsOutOfScreenCoordinates()
    {
        VisionAdvice advice = AdviceResponseParser.Parse("t", """{"status":"resolved","explanation":"","actions":[{"kind":"swipe","x":-10,"y":0,"x2":5000,"y2":250,"duration_ms":300}]}""", AdvisorTestData.Request());
        Assert.Equal(new AgentAction { Kind = AgentActionKind.Swipe, X = 0, Y = 0, X2 = 1, Y2 = 0.5, DurationMs = 300 }, advice.Actions[0]);
    }
}

public sealed class ClaudeApiVisionAdvisorTests
{
    private const string SecretKey = "sk-ant-api03-test-SECRET";

    private sealed class CapturingHandler(HttpStatusCode status, string responseBody) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
        }
    }

    private static string MessageBody(string text, string stopReason = "end_turn")
        => JsonSerializer.Serialize(new
        {
            id = "msg_1",
            type = "message",
            role = "assistant",
            model = "claude-opus-5-5",
            stop_reason = stopReason,
            stop_sequence = (string?)null,
            content = new[] { new { type = "text", text } },
            usage = new { input_tokens = 10, output_tokens = 20 },
        });

    private static ClaudeApiOptions Options(bool fallback = true)
        => new() { ApiKey = SecretKey, MaxRetries = 0, UseServerSideFallback = fallback, BaseAddress = new Uri("https://api.test.invalid/") };

    [Fact]
    public async Task Dispose_LeavesTheCallersHttpClientUsable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient(new CapturingHandler(HttpStatusCode.OK, MessageBody(AdvisorTestData.ResolvedJson)));
        var advisor = new ClaudeApiVisionAdvisor(Options(), http);
        Assert.Equal(VisionAdviceStatus.Resolved, (await advisor.AdviseAsync(AdvisorTestData.Request(), ct)).Status);

        var owned = (Anthropic.AnthropicClient)typeof(ClaudeApiVisionAdvisor)
            .GetField("_ownedClient", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(advisor)!;
        HttpClient sdkHttp = owned.HttpClient;
        Assert.NotSame(http, sdkHttp);

        advisor.Dispose();

        using HttpResponseMessage response = await http.GetAsync("https://api.test.invalid/ping", ct);
        Assert.True(response.IsSuccessStatusCode);
        // The SDK's own HttpClient (replaced by the caller's) is not leaked.
        await Assert.ThrowsAsync<ObjectDisposedException>(() => sdkHttp.GetAsync("https://api.test.invalid/ping", ct));
    }

    [Fact]
    public async Task Advise_SendsImageSchemaEffortFallback_ParsesAnswer()
    {
        var handler = new CapturingHandler(HttpStatusCode.OK, MessageBody(AdvisorTestData.ResolvedJson));
        using var http = new HttpClient(handler);
        using var advisor = new ClaudeApiVisionAdvisor(Options(), http);

        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(VisionAdviceStatus.Resolved, advice.Status);
        Assert.Equal(2, advice.Actions.Count);
        Assert.Equal("claude-api:claude-opus-5-5", advice.AdvisorName);

        HttpRequestMessage request = handler.Request!;
        Assert.StartsWith("https://api.test.invalid/v1/messages", request.RequestUri!.ToString());
        Assert.Equal("Bearer " + SecretKey, request.Headers.Authorization!.ToString()); // this SDK sends ApiKey as a bearer token
        Assert.Contains("server-side-fallback-2026-07-01", string.Join(",", request.Headers.GetValues("anthropic-beta")));

        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        JsonElement root = body.RootElement;
        Assert.Equal("claude-opus-5-5", root.GetProperty("model").GetString());
        Assert.Equal("default", root.GetProperty("fallbacks").GetString());
        Assert.Equal("medium", root.GetProperty("output_config").GetProperty("effort").GetString());
        JsonElement format = root.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("object", format.GetProperty("schema").GetProperty("type").GetString());
        Assert.False(root.TryGetProperty("temperature", out _));
        Assert.False(root.TryGetProperty("top_p", out _));
        JsonElement image = root.GetProperty("messages")[0].GetProperty("content")[0];
        Assert.Equal("image", image.GetProperty("type").GetString());
        Assert.Equal("image/png", image.GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal(Convert.ToBase64String(AdvisorTestData.Request().ImagePng.Span), image.GetProperty("source").GetProperty("data").GetString());
        Assert.Contains("open the daily reward", root.GetProperty("messages")[0].GetProperty("content")[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Advise_HttpError_FailsWithoutLeakingKey()
    {
        var handler = new CapturingHandler(HttpStatusCode.Unauthorized, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");
        using var http = new HttpClient(handler);
        using var advisor = new ClaudeApiVisionAdvisor(Options(fallback: false), http);

        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(VisionAdviceStatus.Failed, advice.Status);
        Assert.Contains("401", advice.Explanation);
        Assert.False(advice.ReachedModel);
        Assert.DoesNotContain(SecretKey, advice.Explanation);
        Assert.False(handler.Request!.Headers.Contains("anthropic-beta") && handler.Request.Headers.GetValues("anthropic-beta").Any(x => x.Contains("server-side-fallback")));
        using JsonDocument body = JsonDocument.Parse(handler.Body!);
        Assert.False(body.RootElement.TryGetProperty("fallbacks", out _));
        Assert.DoesNotContain(SecretKey, Options().ToString());
    }

    [Fact]
    public async Task Advise_Refusal_Fails()
    {
        using var http = new HttpClient(new CapturingHandler(HttpStatusCode.OK, MessageBody("", "refusal")));
        using var advisor = new ClaudeApiVisionAdvisor(Options(), http);
        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);
        Assert.Equal(VisionAdviceStatus.Failed, advice.Status);
        Assert.Contains("refusal", advice.Explanation);
        Assert.True(advice.ReachedModel);
    }

    [Fact]
    public void Options_DefaultModelIsOpusWithMediumEffort()
    {
        var options = new ClaudeApiOptions { ApiKey = SecretKey };
        Assert.Equal("claude-opus-5-5", options.Model);
        Assert.Equal(Anthropic.Models.Beta.Messages.Effort.Medium, options.Effort);
        Assert.True(options.UseServerSideFallback);
    }
}

/// <summary>Fake process: records the spec, checks the image file is there while "running", returns canned output.</summary>
internal sealed class FakeProcessRunner(Func<ProcessSpec, ProcessResult> respond) : IProcessRunner
{
    public ProcessSpec? Spec { get; private set; }

    public Task<ProcessResult> RunAsync(ProcessSpec spec, CancellationToken cancellationToken = default)
    {
        Spec = spec;
        return Task.FromResult(respond(spec));
    }
}

public sealed class CliAdvisorTests
{
    private static ProcessResult Ok(string stdout) => new() { ExitCode = 0, StandardOutput = stdout, StandardError = "" };

    [Fact]
    public async Task ClaudeCli_PassesFlagsAndImagePath_ParsesEnvelope()
    {
        string envelope = JsonSerializer.Serialize(new { type = "result", subtype = "success", is_error = false, result = AdvisorTestData.ResolvedJson });
        string? seenImage = null;
        var runner = new FakeProcessRunner(spec =>
        {
            string dir = spec.Arguments[spec.Arguments.ToList().IndexOf("--add-dir") + 1];
            seenImage = Path.Combine(dir, "screen.png");
            Assert.True(File.Exists(seenImage));
            Assert.Contains(seenImage, spec.StandardInput);
            return Ok(envelope);
        });
        var advisor = new ClaudeCliVisionAdvisor(runner, new ClaudeCliOptions { Model = "sonnet" });

        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(VisionAdviceStatus.Resolved, advice.Status);
        Assert.Equal("claude", runner.Spec!.FileName);
        string[] args = runner.Spec.Arguments.ToArray();
        Assert.Equal(["-p", "--output-format", "json"], args.Take(3).ToArray());
        Assert.Contains("--safe-mode", args);
        Assert.Contains("--strict-mcp-config", args);
        Assert.Contains("--no-session-persistence", args);
        Assert.Equal("Read", args[Array.IndexOf(args, "--tools") + 1]);
        Assert.Equal("Read", args[Array.IndexOf(args, "--allowedTools") + 1]);
        Assert.Equal("Bash,Write,Edit,WebFetch,WebSearch", args[Array.IndexOf(args, "--disallowedTools") + 1]);
        Assert.Equal("dontAsk", args[Array.IndexOf(args, "--permission-mode") + 1]);
        Assert.Equal(["--model", "sonnet"], runner.Spec.Arguments.TakeLast(2).ToArray());
        Assert.False(File.Exists(seenImage));
    }

    [Fact]
    public void ClaudeCli_ErrorEnvelopeAndTimeout_Fail()
    {
        var advisor = new ClaudeCliVisionAdvisor(new FakeProcessRunner(_ => Ok("")));
        Assert.Equal(VisionAdviceStatus.Failed, advisor.ParseOutput(Ok("""{"type":"result","is_error":true,"result":"Not logged in"}"""), AdvisorTestData.Request()).Status);
        Assert.Equal(VisionAdviceStatus.Failed, advisor.ParseOutput(new ProcessResult { ExitCode = -1, StandardOutput = "", StandardError = "", TimedOut = true }, AdvisorTestData.Request()).Status);
        Assert.Equal(VisionAdviceStatus.Failed, advisor.ParseOutput(new ProcessResult { ExitCode = 1, StandardOutput = "", StandardError = "boom" }, AdvisorTestData.Request()).Status);
    }

    [Fact]
    public async Task CodexCli_PassesImageAndReadsLastMessageFile()
    {
        var runner = new FakeProcessRunner(spec =>
        {
            var args = spec.Arguments.ToList();
            Assert.True(File.Exists(args[args.IndexOf("--image") + 1]));
            File.WriteAllText(args[args.IndexOf("--output-last-message") + 1], AdvisorTestData.ResolvedJson);
            return Ok("progress noise");
        });
        var advisor = new CodexCliVisionAdvisor(runner);

        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(VisionAdviceStatus.Resolved, advice.Status);
        Assert.Equal(["exec", "--skip-git-repo-check", "--sandbox", "read-only", "--image"], runner.Spec!.Arguments.Take(5).ToArray());
        Assert.Equal("-", runner.Spec.Arguments[^1]);
    }

    [Fact]
    public async Task ClaudeCli_WithRealFakeProcess_ParsesStdout()
    {
        // A real child process standing in for claude: a .cmd that prints a canned envelope and drains stdin.
        string dir = Path.Combine(Path.GetTempPath(), "agk-cli", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "out.json"), JsonSerializer.Serialize(new { type = "result", is_error = false, result = AdvisorTestData.ResolvedJson }));
            string script = Path.Combine(dir, "fake-claude.cmd");
            File.WriteAllText(script, "@echo off\r\nmore >nul\r\ntype \"%~dp0out.json\"\r\n");

            var advisor = new ClaudeCliVisionAdvisor(new ProcessRunner(), new ClaudeCliOptions { ExecutablePath = script, Timeout = TimeSpan.FromSeconds(30) });
            VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);

            Assert.Equal(VisionAdviceStatus.Resolved, advice.Status);
            Assert.Equal(2, advice.Actions.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ClaudeCli_MissingExecutable_Fails()
    {
        var advisor = new ClaudeCliVisionAdvisor(new ProcessRunner(), new ClaudeCliOptions { ExecutablePath = "agk-no-such-cli-" + Guid.NewGuid().ToString("N") });
        VisionAdvice advice = await advisor.AdviseAsync(AdvisorTestData.Request(), TestContext.Current.CancellationToken);
        Assert.Equal(VisionAdviceStatus.Failed, advice.Status);
        Assert.False(advice.ReachedModel);
    }

    [Fact]
    public void ClaudeCli_ErrorAfterRunning_ReachedTheModel()
    {
        var advisor = new ClaudeCliVisionAdvisor(new FakeProcessRunner(_ => throw new InvalidOperationException()), new ClaudeCliOptions());
        VisionAdvice advice = advisor.ParseOutput(new ProcessResult { ExitCode = 1, StandardOutput = "", StandardError = "boom" }, AdvisorTestData.Request());
        Assert.Equal(VisionAdviceStatus.Failed, advice.Status);
        Assert.True(advice.ReachedModel);
    }

    [Fact]
    public void Parse_BadJson_ReachedTheModel()
        => Assert.True(AdviceResponseParser.Parse("t", "{not json", AdvisorTestData.Request()).ReachedModel);
}

public sealed class ProcessRunnerTests
{
    [Fact]
    public async Task Run_EchoesStdin()
    {
        ProcessResult result = await new ProcessRunner().RunAsync(
            new ProcessSpec { FileName = "cmd.exe", Arguments = ["/c", "more"], StandardInput = "hello\r\n", Timeout = TimeSpan.FromSeconds(30) },
            TestContext.Current.CancellationToken);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello", result.StandardOutput);
    }

    [Fact]
    public async Task Run_Timeout_KillsProcess()
    {
        var stopwatch = Stopwatch.StartNew();
        ProcessResult result = await new ProcessRunner().RunAsync(
            new ProcessSpec { FileName = "cmd.exe", Arguments = ["/c", "ping -n 30 127.0.0.1 >nul"], Timeout = TimeSpan.FromMilliseconds(500) },
            TestContext.Current.CancellationToken);
        Assert.True(result.TimedOut);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task Run_ChildClosesStdinEarly_IsNotKilled_KeepsExitCodeAndOutput()
    {
        // The child closes its stdin handle right away and keeps running; a large stdin then fails to write
        // (broken pipe). That must not kill the child: it still prints and exits with its own code.
        string dir = Path.Combine(Path.GetTempPath(), "agk-cli", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string script = Path.Combine(dir, "close-stdin.ps1");
            File.WriteAllText(script, """
                $k = Add-Type -MemberDefinition '[DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h); [DllImport("kernel32")] public static extern IntPtr GetStdHandle(int n);' -Name K -Namespace AgkTest -PassThru
                [void]$k::CloseHandle($k::GetStdHandle(-10))
                Start-Sleep -Milliseconds 1500
                'done'
                exit 3
                """);

            ProcessResult result = await new ProcessRunner().RunAsync(
                new ProcessSpec
                {
                    FileName = "powershell.exe",
                    Arguments = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script],
                    StandardInput = new string('a', 1_000_000),
                    Timeout = TimeSpan.FromSeconds(60),
                },
                TestContext.Current.CancellationToken);

            Assert.False(result.TimedOut);
            Assert.Equal(3, result.ExitCode);
            Assert.Contains("done", result.StandardOutput);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Run_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(
            new ProcessSpec { FileName = "cmd.exe", Arguments = ["/c", "ping -n 30 127.0.0.1 >nul"], Timeout = TimeSpan.FromSeconds(60) },
            cts.Token));
    }
}
