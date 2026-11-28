using System.Net;
using System.Text.Json;
using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Tests.Fakes;
using AutoGameKit.Graph.Editing.Enums;
using AutoGameKit.Runtime.Commands.Control;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AutoGameKit.Editor.Tests;

/// <summary>The MCP server over real Streamable HTTP on localhost (random port), with the official client.</summary>
public sealed class McpServerTests
{
    [Fact]
    public async Task Tools_AreListed()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        string[] expected =
        [
            "get_project", "list_modules", "get_graph", "get_node", "list_commands", "validate", "add_module", "update_module",
            "rename_module", "remove_module", "add_node", "update_node", "move_node", "remove_node", "connect", "disconnect",
            "undo", "redo", "save_project", "get_history", "list_assets",
        ];
        Assert.All(expected, name => Assert.Contains(tools, x => x.Name == name));
    }

    [Fact]
    public async Task AgentEdits_ReachTheEditorAndCanBeUndoneThere()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        JsonElement added = await CallAsync(client, "add_node", new()
        {
            ["type"] = WaitCommand.Id,
            ["x"] = 250,
            ["y"] = 0,
            ["parameters"] = JsonSerializer.SerializeToElement(new { durationMs = 300 }),
        });
        string id = added.GetProperty("addedNodes")[0].GetProperty("nodeId").GetString()!;
        await CallAsync(client, "connect", new() { ["from"] = "start", ["branch"] = "next", ["to"] = id });

        // The view model (inline dispatcher) already shows the agent's change.
        Assert.NotNull(fixture.Graph.FindNode(id));
        Assert.Single(fixture.Graph.Connections);
        Assert.Equal(AuthorKind.Agent, fixture.Session.RequireDocument().History[^1].Author.Kind);

        JsonElement graph = await CallAsync(client, "get_graph", new());
        Assert.Equal(2, graph.GetProperty("nodes").GetArrayLength());
        Assert.Equal(300, graph.GetProperty("nodes").EnumerateArray().First(x => x.GetProperty("id").GetString() == id)
            .GetProperty("parameters").GetProperty("durationMs").GetInt32());

        fixture.Main.UndoCommand.Execute(null);
        Assert.Empty(fixture.Graph.Connections);
        graph = await CallAsync(client, "get_graph", new());
        Assert.Equal(0, graph.GetProperty("edges").GetArrayLength());
    }

    [Fact]
    public async Task InvalidEdit_ReturnsAnErrorResult()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await client.CallToolAsync("connect",
            new Dictionary<string, object?> { ["from"] = "start", ["branch"] = "next", ["to"] = "missing" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("missing", Text(result));
    }

    [Fact]
    public async Task ModuleTools_AddAndValidate()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        await CallAsync(client, "add_module", new() { ["name"] = "Login", ["outputs"] = new[] { "success", "failure" } });
        JsonElement project = await CallAsync(client, "get_project", new());
        Assert.Equal("Login", project.GetProperty("modules")[0].GetProperty("name").GetString());

        JsonElement commands = await CallAsync(client, "list_commands", new() { ["level"] = "module" });
        Assert.Contains(commands.EnumerateArray(), x => x.GetProperty("type").GetString() == "action.tap");

        JsonElement report = await CallAsync(client, "validate", new());
        Assert.True(report.GetProperty("issues").GetArrayLength() > 0);
        Assert.Contains("Login", fixture.Main.Modules);
    }

    [Fact]
    public async Task OutsideLocalhost_RequiresAnApiKey()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync("0.0.0.0", 0, null, TestContext.Current.CancellationToken));
        Assert.True(McpServerHost.IsLoopback("localhost"));
        Assert.True(McpServerHost.IsLoopback("::1"));
        Assert.False(McpServerHost.IsLoopback("0.0.0.0"));
    }

    [Fact]
    public async Task ApiKey_IsCheckedOnEveryRequest()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, "secret-key", TestContext.Current.CancellationToken);

        using HttpClient http = new();
        using HttpResponseMessage anonymous = await http.PostAsync(host.Endpoint, new StringContent("{}"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        await using McpClient client = await ConnectAsync(host.Endpoint!, new Dictionary<string, string> { ["Authorization"] = "Bearer secret-key" });
        JsonElement project = await CallAsync(client, "get_project", new());
        Assert.Equal("Test project", project.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("evil.example", null, HttpStatusCode.Forbidden)]
    [InlineData("localhost.evil.example", null, HttpStatusCode.Forbidden)]
    [InlineData(null, "http://evil.example", HttpStatusCode.Forbidden)]
    [InlineData(null, "null", HttpStatusCode.Forbidden)]
    [InlineData("localhost", "http://localhost:3000", null)]
    [InlineData("[::1]", "http://127.0.0.1", null)]
    [InlineData(null, null, null)]
    public async Task Loopback_RejectsForeignHostOrOrigin(string? host, string? origin, HttpStatusCode? expected)
    {
        using EditorFixture fixture = new();
        await using McpServerHost host2 = new(fixture.Session, null);
        await host2.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        Uri endpoint = host2.Endpoint!;

        using HttpClient http = new();
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint) { Content = new StringContent("{}") };
        if (host is not null)
            request.Headers.Host = $"{host}:{endpoint.Port}";
        if (origin is not null)
            request.Headers.TryAddWithoutValidation("Origin", origin);
        using HttpResponseMessage response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        if (expected is { } status)
            Assert.Equal(status, response.StatusCode);
        else
            Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Loopback_ClientWithLocalOrigin_Works()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!, new Dictionary<string, string> { ["Origin"] = "http://localhost" });

        JsonElement project = await CallAsync(client, "get_project", new());
        Assert.Equal("Test project", project.GetProperty("name").GetString());
    }

    [Fact]
    public async Task ApiKey_WrongXApiKeyButRightBearer_IsAccepted()
    {
        using EditorFixture fixture = new();
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, "secret-key", TestContext.Current.CancellationToken);

        await using McpClient client = await ConnectAsync(host.Endpoint!, new Dictionary<string, string>
        {
            ["X-Api-Key"] = "stale-key",
            ["Authorization"] = "Bearer secret-key",
        });
        JsonElement project = await CallAsync(client, "get_project", new());
        Assert.Equal("Test project", project.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Endpoint_ShowsTheBoundAddress()
    {
        using EditorFixture fixture = new();
        // Binding 0.0.0.0 for real opens a port to the network and makes Windows Firewall ask: opt-in only.
        Assert.SkipUnless(Environment.GetEnvironmentVariable("AUTOGAMEKIT_NETWORK_TESTS") == "1",
            "Set AUTOGAMEKIT_NETWORK_TESTS=1 to run (listens on 0.0.0.0).");
        await using McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("0.0.0.0", 0, "secret-key", TestContext.Current.CancellationToken);

        Assert.Equal("0.0.0.0", host.Endpoint!.Host);
        Assert.Equal(McpServerHost.EndpointPath, host.Endpoint.AbsolutePath);
    }

    private static async Task<McpClient> ConnectAsync(Uri endpoint, Dictionary<string, string>? headers = null)
    {
        HttpClientTransport transport = new(new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = headers,
        });
        return await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.IsError ?? false, Text(result));
        return JsonDocument.Parse(Text(result)).RootElement.Clone();
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(x => x.Text));
}
