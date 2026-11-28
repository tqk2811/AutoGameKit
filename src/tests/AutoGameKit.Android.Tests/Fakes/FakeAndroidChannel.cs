using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Android.Interfaces;

namespace AutoGameKit.Android.Tests.Fakes;

/// <summary>Channel that knows its screen size (like scrcpy) and records input.</summary>
internal sealed class FakeAndroidChannel : IAndroidChannel
{
    public FakeAndroidChannel(Size screenSize)
    {
        Size = screenSize;
    }

    /// <summary>Current video size; change it to simulate a rotation.</summary>
    public Size Size { get; set; }

    public Size? ScreenSize => Size;

    public bool IsAlive { get; private set; } = true;

    public bool IsDisposed { get; private set; }

    public ConcurrentQueue<string> Actions { get; } = new();

    /// <summary>When set, captures wait for it (lets a test hold a capture in flight).</summary>
    public Task? CaptureGate { get; set; }

    /// <summary>When set, dispose waits for it before it finishes (lets a test hold a dispose in flight).</summary>
    public Task? DisposeGate { get; set; }

    public TaskCompletionSource DisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource CaptureStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event EventHandler? Disconnected;

    public void Disconnect()
    {
        IsAlive = false;
        Disconnected?.Invoke(this, EventArgs.Empty);
    }

    public async Task<Bitmap> CaptureAsync(CancellationToken cancellationToken)
    {
        CaptureStarted.TrySetResult();
        if (CaptureGate is Task gate)
            await gate.WaitAsync(cancellationToken);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return new Bitmap(Size.Width, Size.Height);
    }

    public Task TapAsync(Point point, CancellationToken cancellationToken) => Record($"tap {point.X},{point.Y}");

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken) => Record($"longpress {point.X},{point.Y}");

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken)
        => Record($"swipe {from.X},{from.Y} {to.X},{to.Y}");

    public Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken) => Record($"key {androidKeyCode}");

    public Task InputTextAsync(string text, CancellationToken cancellationToken) => Record($"text {text}");

    public async ValueTask DisposeAsync()
    {
        DisposeStarted.TrySetResult();
        if (DisposeGate is Task gate)
            await gate;
        IsDisposed = true;
    }

    private Task Record(string action)
    {
        Actions.Enqueue(action);
        return Task.CompletedTask;
    }
}
