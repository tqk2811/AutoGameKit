using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>A device with a black screen that records taps.</summary>
internal sealed class FakeDevice(DeviceInfo info) : IDevice
{
    public DeviceInfo Info { get; } = info;

    public bool IsAlive => true;

    public ConcurrentQueue<string> Actions { get; } = new();

#pragma warning disable CS0067 // Never disconnects.
    public event EventHandler? Disconnected;
#pragma warning restore CS0067

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default) => Task.FromResult(new Size(100, 50));

    public Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        Bitmap bitmap = new(100, 50);
        using (Graphics graphics = Graphics.FromImage(bitmap))
            graphics.Clear(Color.Black);
        return Task.FromResult(new Frame(bitmap, Info.Key));
    }

    public Task TapAsync(System.Drawing.Point point, CancellationToken cancellationToken = default) => Record($"tap {point.X},{point.Y}");

    public Task LongPressAsync(System.Drawing.Point point, TimeSpan duration, CancellationToken cancellationToken = default) => Record("longpress");

    public Task SwipeAsync(System.Drawing.Point from, System.Drawing.Point to, TimeSpan duration, CancellationToken cancellationToken = default) => Record("swipe");

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default) => Record($"key {key}");

    public Task InputTextAsync(string text, CancellationToken cancellationToken = default) => Record($"text {text}");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task Record(string action)
    {
        Actions.Enqueue(action);
        return Task.CompletedTask;
    }
}
