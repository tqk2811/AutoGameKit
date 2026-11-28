using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device.Tests.Fakes;

public sealed class FakeDeviceProvider : IDeviceProvider
{
    private int _openCount;
    private int _failuresLeft;
    private readonly TaskCompletionSource _openStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

    /// <summary>Every device created by <see cref="OpenAsync"/>, in creation order.</summary>
    public ConcurrentQueue<FakeDevice> Created { get; } = new();

    /// <summary>When set, each open waits for this task before finishing (lets a test hold opens in flight).</summary>
    public Task? OpenGate { get; set; }

    /// <summary>Completes when the first open has started.</summary>
    public Task OpenStarted => _openStarted.Task;

    /// <summary>Tokens the provider received, to check that opens do not use a caller's token.</summary>
    public ConcurrentQueue<CancellationToken> ReceivedTokens { get; } = new();

    public Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(Devices);

    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _openCount);
        ReceivedTokens.Enqueue(cancellationToken);
        _openStarted.TrySetResult();
        if (OpenGate is Task gate)
        {
            // Plain await when the token cannot cancel, so a gate with synchronous continuations runs
            // the rest of the open inline.
            if (cancellationToken.CanBeCanceled)
                await gate.WaitAsync(cancellationToken);
            else
                await gate;
        }
        if (Interlocked.Decrement(ref _failuresLeft) >= 0)
            throw new InvalidOperationException("Simulated open failure.");
        FakeDevice device = new(info, new Size(100, 50));
        Created.Enqueue(device);
        return device;
    }
}
