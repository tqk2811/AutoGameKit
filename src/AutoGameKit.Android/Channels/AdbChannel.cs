using System.Drawing;
using AutoGameKit.Android.Interfaces;
using AutoGameKit.Android.Helpers;

namespace AutoGameKit.Android.Channels;

/// <summary>Capture with <c>screencap</c>, input with <c>input tap/swipe/keyevent/text</c>.</summary>
internal sealed class AdbChannel : IAndroidChannel
{
    private readonly AdbCommandRunner _runner;

    public AdbChannel(AdbCommandRunner runner)
    {
        _runner = runner;
    }

    public Size? ScreenSize => null;

    // Device loss over adb is tracked by AdbCommandRunner; this channel has no connection of its own.
    public bool IsAlive => true;

    public event EventHandler? Disconnected
    {
        add { }
        remove { }
    }

    public Task<Bitmap> CaptureAsync(CancellationToken cancellationToken) => _runner.ScreencapAsync(cancellationToken);

    public Task TapAsync(Point point, CancellationToken cancellationToken)
        => _runner.ShellAsync($"input tap {point.X} {point.Y}", cancellationToken);

    // "input swipe" with the same start and end point is the standard long press.
    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken)
        => SwipeAsync(point, point, duration, cancellationToken);

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken)
        => _runner.ShellAsync($"input swipe {from.X} {from.Y} {to.X} {to.Y} {ToMilliseconds(duration)}", cancellationToken);

    public Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken)
        => _runner.ShellAsync($"input keyevent {androidKeyCode}", cancellationToken);

    /// <remarks><c>input text</c> only types ASCII; use scrcpy for other characters.</remarks>
    public Task InputTextAsync(string text, CancellationToken cancellationToken)
    {
        if (text.Any(c => c > 0x7E || c < 0x20))
            throw new NotSupportedException("adb 'input text' only supports printable ASCII; enable scrcpy for other characters.");
        return TypeAsync(text, cancellationToken);
    }

    private async Task TypeAsync(string text, CancellationToken cancellationToken)
    {
        foreach (string command in AdbTextEscaper.BuildInputTextCommands(text))
            await _runner.ShellAsync(command, cancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static long ToMilliseconds(TimeSpan duration) => Math.Max(1, (long)duration.TotalMilliseconds);
}
