using System.Net;
using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Tests.Fakes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AutoGameKit.Editor.Tests;

/// <summary>MCP test runs are limited to the device selected in the Editor or listed by the user.</summary>
public sealed class McpRunToolsTests
{
    [Fact]
    public async Task StartRun_OnADeviceNotSelected_IsRefused()
    {
        using EditorFixture fixture = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [new FakeDeviceProvider()]);
        await using McpServerHost host = new(fixture.Session, runs, () => new EditorSettings());
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await StartRunAsync(client);

        Assert.True(result.IsError);
        Assert.Contains("not allowed", Text(result));
        Assert.False(runs.IsRunning);
        Assert.Empty(runs.Log);
    }

    [Fact]
    public async Task StartRun_OnTheSelectedDevice_Runs()
    {
        using EditorFixture fixture = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [new FakeDeviceProvider()]);
        runs.SelectedDeviceKey = FakeDeviceProvider.Device.Key;
        await using McpServerHost host = new(fixture.Session, runs, () => new EditorSettings());
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await StartRunAsync(client);

        Assert.False(result.IsError ?? false, Text(result));
        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StartRun_SelectedButTurnedOff_IsRefused()
    {
        using EditorFixture fixture = new();
        EditorSettings settings = new() { McpRunEnabled = false };
        await using RunController runs = new(fixture.Session, () => settings, [new FakeDeviceProvider()]);
        runs.SelectedDeviceKey = FakeDeviceProvider.Device.Key;
        await using McpServerHost host = new(fixture.Session, runs, () => settings);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await StartRunAsync(client);

        Assert.True(result.IsError);
        Assert.Contains("turned off", Text(result));
    }

    [Fact]
    public async Task StartRun_OnAnAllowedDevice_Runs()
    {
        using EditorFixture fixture = new();
        EditorSettings settings = new() { McpRunAllowedDevices = "other; " + FakeDeviceProvider.Device.Key };
        await using RunController runs = new(fixture.Session, () => settings, [new FakeDeviceProvider()]);
        await using McpServerHost host = new(fixture.Session, runs, () => settings);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await StartRunAsync(client);

        Assert.False(result.IsError ?? false, Text(result));
        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutsideLocalhost_RunToolsOnlyWhenTurnedOn(bool outside)
    {
        using EditorFixture fixture = new();
        EditorSettings settings = new() { McpRunOutsideLocalhost = outside };
        await using RunController runs = new(fixture.Session, () => settings, [new FakeDeviceProvider()]);
        // Rules of 0.0.0.0, socket on 127.0.0.1: no port opened to the network.
        await using McpServerHost host = new(fixture.Session, runs, () => settings) { TestBindAddress = IPAddress.Loopback };
        await host.StartAsync("0.0.0.0", 0, "key", TestContext.Current.CancellationToken);
        Uri endpoint = new($"http://127.0.0.1:{host.Endpoint!.Port}{McpServerHost.EndpointPath}");
        await using McpClient client = await ConnectAsync(endpoint, new Dictionary<string, string> { ["X-Api-Key"] = "key" });

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(outside, tools.Any(x => x.Name == "start_run"));
        Assert.Contains(tools, x => x.Name == "get_project");
    }

    [Fact]
    public async Task StartRun_PolicyTurnedOffWhileListingDevices_IsRefused()
    {
        using EditorFixture fixture = new();
        EditorSettings settings = new();
        HookedDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => settings, [provider]);
        runs.SelectedDeviceKey = FakeDeviceProvider.Device.Key;
        // Allowed when start_run checks first, turned off while it lists the devices.
        provider.OnList = () => settings = new EditorSettings { McpRunEnabled = false };
        await using McpServerHost host = new(fixture.Session, runs, () => settings);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        CallToolResult result = await StartRunAsync(client);

        Assert.True(result.IsError);
        Assert.Contains("turned off", Text(result));
        Assert.False(runs.IsRunning);
        Assert.Null(provider.Opened);
    }

    [Fact]
    public async Task StartRun_WhileTheEditorIsBusy_IsRefused()
    {
        using EditorFixture fixture = new();
        FakeDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        runs.SelectedDeviceKey = FakeDeviceProvider.Device.Key;
        await using McpServerHost host = new(fixture.Session, runs, () => new EditorSettings());
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);
        await using McpClient client = await ConnectAsync(host.Endpoint!);

        using (fixture.Session.BlockAgentEdits())
        {
            CallToolResult result = await StartRunAsync(client);

            Assert.True(result.IsError);
            Assert.Contains("busy", Text(result));
            Assert.False(runs.IsRunning);
            Assert.Null(provider.Opened);
        }

        Assert.False((await StartRunAsync(client)).IsError ?? false);
        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    /// <summary>Fake device provider that runs a callback when the devices are listed.</summary>
    private sealed class HookedDeviceProvider : AutoGameKit.Device.Interfaces.IDeviceProvider
    {
        private readonly FakeDeviceProvider _inner = new();

        public Action? OnList { get; set; }

        public FakeDevice? Opened => _inner.Opened;

        public AutoGameKit.Device.Enums.DevicePlatform Platform => _inner.Platform;

        public Task<IReadOnlyList<AutoGameKit.Device.Models.DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
        {
            OnList?.Invoke();
            return _inner.ListAsync(cancellationToken);
        }

        public Task<AutoGameKit.Device.Interfaces.IDevice> OpenAsync(AutoGameKit.Device.Models.DeviceInfo info, CancellationToken cancellationToken = default)
            => _inner.OpenAsync(info, cancellationToken);
    }

    private static Task<CallToolResult> StartRunAsync(McpClient client)
        => client.CallToolAsync("start_run", new Dictionary<string, object?> { ["deviceKey"] = FakeDeviceProvider.Device.Key },
            cancellationToken: TestContext.Current.CancellationToken).AsTask();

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

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(x => x.Text));
}
