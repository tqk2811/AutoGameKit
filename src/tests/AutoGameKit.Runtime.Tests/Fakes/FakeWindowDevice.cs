using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>A device that is NOT Android (like a Windows window): plain <see cref="IDevice"/> over a <see cref="FakeDevice"/>.</summary>
public sealed class FakeWindowDevice(string id = "win1") : IDevice
{
    private readonly FakeDevice _inner = new(id);

    public DeviceInfo Info { get; } = new() { Id = id, Name = id, Platform = DevicePlatform.Windows };

    public IReadOnlyCollection<string> Actions => _inner.Actions;

    public bool IsAlive => _inner.IsAlive;

    public event EventHandler? Disconnected
    {
        add => _inner.Disconnected += value;
        remove => _inner.Disconnected -= value;
    }

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default) => _inner.GetScreenSizeAsync(cancellationToken);

    public Task<Frame> CaptureAsync(CancellationToken cancellationToken = default) => _inner.CaptureAsync(cancellationToken);

    public Task TapAsync(Point point, CancellationToken cancellationToken = default) => _inner.TapAsync(point, cancellationToken);

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
        => _inner.LongPressAsync(point, duration, cancellationToken);

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
        => _inner.SwipeAsync(from, to, duration, cancellationToken);

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default) => _inner.KeyAsync(key, cancellationToken);

    public Task InputTextAsync(string text, CancellationToken cancellationToken = default) => _inner.InputTextAsync(text, cancellationToken);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
