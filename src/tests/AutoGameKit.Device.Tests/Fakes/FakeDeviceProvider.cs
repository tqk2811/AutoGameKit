using System.Drawing;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device.Tests.Fakes;

public sealed class FakeDeviceProvider : IDeviceProvider
{
    private int _openCount;
    private int _failuresLeft;

    public FakeDeviceProvider(DevicePlatform platform, int deviceCount, int failFirstOpens = 0)
    {
        Platform = platform;
        Devices = Enumerable.Range(1, deviceCount)
            .Select(i => new DeviceInfo { Id = $"dev{i}", Name = $"Device {i}", Platform = platform })
            .ToList();
        _failuresLeft = failFirstOpens;
    }

    public DevicePlatform Platform { get; }

    public IReadOnlyList<DeviceInfo> Devices { get; }

    public int OpenCount => Volatile.Read(ref _openCount);

    /// <summary>Delay of each open, to make concurrent opens overlap.</summary>
    public TimeSpan OpenDelay { get; init; } = TimeSpan.Zero;

    public Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(Devices);

    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _openCount);
        if (OpenDelay > TimeSpan.Zero)
            await Task.Delay(OpenDelay, cancellationToken);
        if (Interlocked.Decrement(ref _failuresLeft) >= 0)
            throw new InvalidOperationException("Simulated open failure.");
        return new FakeDevice(info, new Size(100, 50));
    }
}
