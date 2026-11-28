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
    public async Task OpenAsync_ConcurrentCallsForSameDevice_OpenOnce()
    {
        FakeDeviceProvider provider = new(DevicePlatform.Android, 1) { OpenDelay = TimeSpan.FromMilliseconds(100) };
        await using DeviceManager manager = new([provider]);
        DeviceInfo info = provider.Devices[0];

        IDevice[] devices = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => manager.OpenAsync(info, Ct)));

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

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value
            && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
