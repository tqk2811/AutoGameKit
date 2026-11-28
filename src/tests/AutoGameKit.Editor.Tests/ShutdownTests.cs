using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Tests.Fakes;

namespace AutoGameKit.Editor.Tests;

/// <summary>Editor exit blocks the UI thread on the disposal of the services: it must not need that thread.</summary>
public sealed class ShutdownTests
{
    [Fact]
    public async Task McpServerHost_DisposedBlockingOnASingleThreadContext_DoesNotHang()
    {
        using EditorFixture fixture = new();
        McpServerHost host = new(fixture.Session, null);
        await host.StartAsync("127.0.0.1", 0, null, TestContext.Current.CancellationToken);

        bool ended = BlockedSynchronizationContext.RunBlocking(
            () => host.DisposeAsync().AsTask().GetAwaiter().GetResult(), TimeSpan.FromSeconds(15));

        Assert.True(ended, "Disposing the MCP server deadlocked on the blocked context.");
        Assert.False(host.IsRunning);
    }

    [Fact]
    public void RunController_DisposedBlockingOnASingleThreadContext_DoesNotHang()
    {
        using EditorFixture fixture = new();
        RunController runs = new(fixture.Session, () => new EditorSettings(), [new FakeDeviceProvider()]);

        bool ended = BlockedSynchronizationContext.RunBlocking(
            () => runs.DisposeAsync().AsTask().GetAwaiter().GetResult(), TimeSpan.FromSeconds(15));

        Assert.True(ended, "Disposing the run controller deadlocked on the blocked context.");
    }
}
