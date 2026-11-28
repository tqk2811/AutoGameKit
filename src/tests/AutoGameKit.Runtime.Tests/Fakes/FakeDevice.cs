using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>Android-like fake: records every action, shows a solid color screen that tests can change.</summary>
public sealed class FakeDevice : IAndroidDevice
{
    private volatile bool _killed;
    private int _color = Color.Black.ToArgb();

    public FakeDevice(string id = "dev1", Size? screenSize = null)
    {
        Info = new DeviceInfo { Id = id, Name = id, Platform = DevicePlatform.Android };
        ScreenSize = screenSize ?? new Size(100, 50);
    }

    public DeviceInfo Info { get; }

    public Size ScreenSize { get; }

    public ConcurrentQueue<string> Actions { get; } = new();

    public ConcurrentDictionary<string, bool> RunningApps { get; } = new();

    public int Captures;

    /// <summary>Called on every tap (after recording it), e.g. to change the screen.</summary>
    public Action<Point>? OnTap { get; set; }

    public Color ScreenColor
    {
        get => Color.FromArgb(Volatile.Read(ref _color));
        set => Volatile.Write(ref _color, value.ToArgb());
    }

    public bool IsAlive => !_killed;

    public event EventHandler? Disconnected;

    public void Kill()
    {
        _killed = true;
        Disconnected?.Invoke(this, EventArgs.Empty);
    }

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default) => Task.FromResult(ScreenSize);

    public Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDead();
        Interlocked.Increment(ref Captures);
        Bitmap bitmap = new(ScreenSize.Width, ScreenSize.Height);
        using (Graphics graphics = Graphics.FromImage(bitmap))
            graphics.Clear(ScreenColor);
        return Task.FromResult(new Frame(bitmap, Info.Key));
    }

    /// <summary>Taps fail (the device stays alive), e.g. to test a failing replay.</summary>
    public bool FailTaps { get; set; }

    public Task TapAsync(Point point, CancellationToken cancellationToken = default)
    {
        if (FailTaps && !_killed)
            throw new InvalidOperationException("Tap rejected.");
        Record($"tap {point.X},{point.Y}");
        OnTap?.Invoke(point);
        return Task.CompletedTask;
    }

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
        => Record($"longpress {point.X},{point.Y} {duration.TotalMilliseconds}");

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
        => Record($"swipe {from.X},{from.Y} {to.X},{to.Y} {duration.TotalMilliseconds}");

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default) => Record($"key {key}");

    public Task InputTextAsync(string text, CancellationToken cancellationToken = default) => Record($"text {text}");

    public Task BackAsync(CancellationToken cancellationToken = default) => Record("back");

    public Task HomeAsync(CancellationToken cancellationToken = default) => Record("home");

    public Task StartAppAsync(string packageName, string? activity = null, CancellationToken cancellationToken = default)
    {
        RunningApps[packageName] = true;
        return Record($"start {packageName}");
    }

    public Task StopAppAsync(string packageName, CancellationToken cancellationToken = default)
    {
        RunningApps.TryRemove(packageName, out _);
        return Record($"stop {packageName}");
    }

    public Task<string?> GetForegroundAppAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(RunningApps.Keys.FirstOrDefault());

    public Task<bool> IsAppRunningAsync(string packageName, CancellationToken cancellationToken = default)
        => Task.FromResult(RunningApps.ContainsKey(packageName));

    public Task<string> ShellAsync(string command, CancellationToken cancellationToken = default) => Task.FromResult("");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task Record(string action)
    {
        ThrowIfDead();
        Actions.Enqueue(action);
        return Task.CompletedTask;
    }

    private void ThrowIfDead()
    {
        if (_killed)
            throw new IOException("Device is gone.");
    }
}
