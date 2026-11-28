using System.Drawing;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Device.Tests.Fakes;

namespace AutoGameKit.Device.Tests;

public class DeviceManagerTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListAsync_MergesAllProviders()
    {
        await using DeviceManager manager = new([
            new FakeDeviceProvider(DevicePlatform.Android, 2),
            new FakeDeviceProvider(DevicePlatform.Windows, 3)]);

        IReadOnlyList<DeviceInfo> list = await manager.ListAsync(Ct);

        Assert.Equal(5, list.Count);
        Assert.Equal(5, list.Select(x => x.Key).Distinct().Count());
    }

    [Fact]
    public void Constructor_RejectsTwoProvidersOfSamePlatform()
        => Assert.Throws<ArgumentException>(() => new DeviceManager([
            new FakeDeviceProvider(DevicePlatform.Android, 1),
            new FakeDeviceProvider(DevicePlatform.Android, 1)]));

    [Fact]
    public async Task OpenAsync_OpenFailsAfterEveryCallerCancelled_NoUnobservedException()
    {
        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            Interlocked.Increment(ref unobserved);
            e.SetObserved();
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenGate = gate.Task };
            await using DeviceManager manager = new([provider]);
            using CancellationTokenSource cts = new();

            Task<IDevice> open = manager.OpenAsync(provider.Devices[0], cts.Token);
            await provider.OpenStarted.WaitAsync(Guard, Ct);
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);

            gate.SetException(new InvalidOperationException("Simulated late open failure."));
            // The failed open removes its entry from the manager; give it time to run.
            await Task.Delay(300, Ct);
            open = null!;
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.Equal(0, Volatile.Read(ref unobserved));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    [Fact]
    public async Task OpenAsync_ConcurrentCallsForSameDevice_OpenOnce()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenGate = gate.Task };
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];

        Task<IDevice>[] opens = Enumerable.Range(0, 10).Select(_ => manager.OpenAsync(info, Ct)).ToArray();
        await provider.OpenStarted.WaitAsync(Guard, Ct);
        gate.SetResult();
        IDevice[] devices = await Task.WhenAll(opens);

        Assert.Equal(1, provider.OpenCount);
        Assert.All(devices, d => Assert.Same(devices[0], d));
        Assert.Single(manager.OpenDevices);
    }

    [Fact]
    public async Task OpenAsync_FailedOpenCanBeRetried()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1, failFirstOpens: 1);
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.OpenAsync(info, Ct));
        IDevice device = await manager.OpenAsync(info, Ct);

        Assert.Equal(2, provider.OpenCount);
        Assert.Equal(info, device.Info);
    }

    [Fact]
    public async Task RunOnEachAsync_RunsAllDevicesAtTheSameTime()
    {
        const int count = 8;
        FakeDeviceProvider provider = new(DevicePlatform.Android, count);
        await using DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(provider.Devices, Ct);

        // Each work item waits until every device has started: only passes if they all run concurrently.
        int started = 0;
        TaskCompletionSource allStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<DeviceRunResult> results = await manager.RunOnEachAsync(devices, async (device, ct) =>
        {
            if (Interlocked.Increment(ref started) == count)
                allStarted.TrySetResult();
            await allStarted.Task.WaitAsync(Guard, ct);
            await device.TapAsync(new Point(1, 2), ct);
        }, cancellationToken: Ct);

        Assert.All(results, r => Assert.True(r.Succeeded, r.Error?.ToString()));
        Assert.All(devices.Cast<FakeDevice>(), d => Assert.Equal(new[] { "tap 1,2" }, d.Actions));
    }

    [Fact]
    public async Task RunOnEachAsync_OneFailureDoesNotStopOthers()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Windows, 3);
        await using DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(provider.Devices, Ct);

        IReadOnlyList<DeviceRunResult> results = await manager.RunOnEachAsync(devices, async (device, ct) =>
        {
            if (device.Info.Id == "dev2")
                throw new InvalidOperationException("boom");
            await device.KeyAsync(DeviceKey.Enter, ct);
        }, cancellationToken: Ct);

        Assert.Equal(2, results.Count(r => r.Succeeded));
        DeviceRunResult failed = Assert.Single(results, r => !r.Succeeded);
        Assert.Equal("dev2", failed.Device.Info.Id);
        Assert.IsType<InvalidOperationException>(failed.Error);
    }

    [Fact]
    public async Task RunOnEachAsync_RespectsMaxParallel()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 6);
        await using DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(provider.Devices, Ct);
        int running = 0;
        int maxRunning = 0;

        await manager.RunOnEachAsync(devices, async (_, ct) =>
        {
            int now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            await Task.Delay(50, ct);
            Interlocked.Decrement(ref running);
        }, maxParallel: 2, cancellationToken: Ct);

        Assert.InRange(maxRunning, 1, 2);
    }

    [Fact]
    public async Task RunOnEachAsync_CancellationReachesEveryDevice()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 3);
        await using DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(provider.Devices, Ct);
        using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(100));

        IReadOnlyList<DeviceRunResult> results = await manager.RunOnEachAsync(
            devices, (_, ct) => Task.Delay(Guard, ct), cancellationToken: cts.Token);

        Assert.All(results, r => Assert.IsAssignableFrom<OperationCanceledException>(r.Error));
    }

    [Fact]
    public async Task DisposeAsync_DisposesOpenedDevices()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 2);
        DeviceManager manager = new([provider]);
        IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(provider.Devices, Ct);

        await manager.DisposeAsync();

        Assert.All(devices.Cast<FakeDevice>(), d => Assert.True(d.IsDisposed));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.ListAsync(Ct));
    }

    [Fact]
    public async Task CloseAsync_DisposesAndForgetsDevice()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1);
        await using DeviceManager manager = new([provider]);
        FakeDevice device = (FakeDevice)await manager.OpenAsync(provider.Devices[0], Ct);

        await manager.CloseAsync(device.Info.Key);

        Assert.True(device.IsDisposed);
        Assert.Empty(manager.OpenDevices);
    }

    [Fact]
    public async Task OpenAsync_DoesNotPassCallerTokenToProvider()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1);
        await using DeviceManager manager = new([provider]);
        using CancellationTokenSource cts = new();

        await manager.OpenAsync(provider.Devices[0], cts.Token);

        Assert.All(provider.ReceivedTokens, t => Assert.False(t.CanBeCanceled));
    }

    [Fact]
    public async Task OpenAsync_CancelOneCaller_OtherCallerStillGetsDevice()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenGate = gate.Task };
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];
        using CancellationTokenSource first = new();

        Task<IDevice> cancelled = manager.OpenAsync(info, first.Token);
        Task<IDevice> other = manager.OpenAsync(info, Ct);
        await provider.OpenStarted.WaitAsync(Guard, Ct);
        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        gate.SetResult();

        IDevice device = await other.WaitAsync(Guard, Ct);
        Assert.Equal(1, provider.OpenCount);
        Assert.Same(device, Assert.Single(manager.OpenDevices));
    }

    [Fact]
    public async Task OpenAsync_CallerCancelledThenOpenFails_EntryIsRemovedAndNextOpenRetries()
    {
        // Synchronous continuations: SetResult runs the failing open, and the manager's handling of
        // that failure, before it returns.
        TaskCompletionSource gate = new();
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1, failFirstOpens: 1) { OpenGate = gate.Task };
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];
        using CancellationTokenSource cts = new();

        Task<IDevice> open = manager.OpenAsync(info, cts.Token);
        await provider.OpenStarted.WaitAsync(Guard, Ct);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
        // The open fails after its only caller left: the failure must still clear the entry.
        gate.SetResult();

        IDevice device = await manager.OpenAsync(info, Ct);
        Assert.Equal(2, provider.OpenCount);
        Assert.Equal(info, device.Info);
    }

    [Fact]
    public async Task DisposeAsync_WhileOpenRuns_DisposesDeviceAndOpenThrowsObjectDisposed()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenGate = gate.Task };
        DeviceManager manager = new([provider]);

        Task<IDevice> open = manager.OpenAsync(provider.Devices[0], Ct);
        await provider.OpenStarted.WaitAsync(Guard, Ct);
        Task dispose = manager.DisposeAsync().AsTask();
        Assert.False(dispose.IsCompleted, "Dispose must wait for the running open.");
        gate.SetResult();

        await dispose.WaitAsync(Guard, Ct);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => open);
        FakeDevice created = Assert.Single(provider.Created);
        Assert.True(created.IsDisposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.OpenAsync(provider.Devices[0], Ct));
    }

    [Fact]
    public async Task CloseAsync_WhileOpenRuns_WaitsThenDisposes()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenGate = gate.Task };
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];

        Task<IDevice> open = manager.OpenAsync(info, Ct);
        await provider.OpenStarted.WaitAsync(Guard, Ct);
        Task close = manager.CloseAsync(info.Key);
        Assert.False(close.IsCompleted, "Close must wait for the running open.");
        gate.SetResult();

        await close.WaitAsync(Guard, Ct);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => open);
        Assert.True(Assert.Single(provider.Created).IsDisposed);
        Assert.Empty(manager.OpenDevices);
    }

    [Fact]
    public async Task OpenAsync_DeadDevice_IsDisposedAndReopened()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1);
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];
        FakeDevice first = (FakeDevice)await manager.OpenAsync(info, Ct);

        first.Kill();
        Assert.Empty(manager.OpenDevices);
        IDevice second = await manager.OpenAsync(info, Ct);

        Assert.NotSame(first, second);
        Assert.True(first.IsDisposed);
        Assert.Equal(2, provider.OpenCount);
        Assert.Same(second, Assert.Single(manager.OpenDevices));
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value
            && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
