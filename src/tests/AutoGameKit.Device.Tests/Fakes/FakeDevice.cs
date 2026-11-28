using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device.Tests.Fakes;

/// <summary>In-memory device that records the actions it receives.</summary>
public sealed class FakeDevice : IDevice
{
    public FakeDevice(DeviceInfo info, Size screenSize)
    {
        Info = info;
        ScreenSize = screenSize;
    }

    public DeviceInfo Info { get; }

    public Size ScreenSize { get; }

    public ConcurrentQueue<string> Actions { get; } = new();

    public bool IsDisposed { get; private set; }

    private volatile bool _killed;

    public bool IsAlive => !_killed && !IsDisposed;

    public event EventHandler? Disconnected;

    /// <summary>Simulates the device going away (cable pulled, window closed).</summary>
    public void Kill()
    {
        _killed = true;
        Disconnected?.Invoke(this, EventArgs.Empty);
    }

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default) => Task.FromResult(ScreenSize);

    public Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new Frame(new Bitmap(ScreenSize.Width, ScreenSize.Height), Info.Key));

    public Task TapAsync(Point point, CancellationToken cancellationToken = default) => Record($"tap {point.X},{point.Y}");

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
        => Record($"longpress {point.X},{point.Y} {duration.TotalMilliseconds}");

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
        => Record($"swipe {from.X},{from.Y} {to.X},{to.Y}");

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default) => Record($"key {key}");

    public Task InputTextAsync(string text, CancellationToken cancellationToken = default) => Record($"text {text}");

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return ValueTask.CompletedTask;
    }

    private Task Record(string action)
    {
        Actions.Enqueue(action);
        return Task.CompletedTask;
    }
}
