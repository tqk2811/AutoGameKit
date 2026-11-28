using System.Drawing;
using System.Text.Json.Serialization;
using AutoGameKit.Device.Enums;
using AutoGameKit.Runtime.Enums;

namespace AutoGameKit.Runtime.Models;

/// <summary>
/// One device action of a stuck resolution, plain data so the Agent can store it with the situation and
/// replay it later on another device.
/// <para>
/// Points are NORMALIZED: <see cref="X"/>/<see cref="ToX"/> are fractions of the screen width and
/// <see cref="Y"/>/<see cref="ToY"/> of the height, 0..1, relative to the <see cref="Models.StuckContext.Frame"/>
/// the handler saw. The session multiplies them by the screen size of the device at replay time (values outside
/// 0..1 are clamped), so a resolution learned on one resolution replays on another.
/// </para>
/// </summary>
public sealed record ReplayAction
{
    [JsonConverter(typeof(JsonStringEnumConverter<ReplayActionKind>))]
    public required ReplayActionKind Kind { get; init; }

    /// <summary>Point of a tap/long press, start of a swipe: fraction of the screen width (0..1).</summary>
    public double X { get; init; }

    /// <summary>Fraction of the screen height (0..1).</summary>
    public double Y { get; init; }

    /// <summary>End of a swipe: fraction of the screen width (0..1).</summary>
    public double ToX { get; init; }

    /// <summary>End of a swipe: fraction of the screen height (0..1).</summary>
    public double ToY { get; init; }

    /// <summary>Long press/swipe duration or wait time, in milliseconds.</summary>
    public int DurationMs { get; init; }

    /// <summary>Key of a <see cref="ReplayActionKind.Key"/> action.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DeviceKey>))]
    public DeviceKey? Key { get; init; }

    /// <summary>Text of a <see cref="ReplayActionKind.Text"/> action.</summary>
    public string? Text { get; init; }

    /// <summary>Tap at normalized (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static ReplayAction Tap(double x, double y) => new() { Kind = ReplayActionKind.Tap, X = x, Y = y };

    public static ReplayAction LongPress(double x, double y, TimeSpan duration)
        => new() { Kind = ReplayActionKind.LongPress, X = x, Y = y, DurationMs = (int)duration.TotalMilliseconds };

    public static ReplayAction Swipe(double fromX, double fromY, double toX, double toY, TimeSpan duration)
        => new() { Kind = ReplayActionKind.Swipe, X = fromX, Y = fromY, ToX = toX, ToY = toY, DurationMs = (int)duration.TotalMilliseconds };

    /// <summary>Normalizes a pixel <paramref name="point"/> of a screen of <paramref name="screen"/> size (e.g. a point on the stuck frame).</summary>
    public static (double X, double Y) Normalize(Point point, Size screen)
    {
        if (screen.Width <= 0 || screen.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(screen), screen, "The screen size must be positive.");
        return ((double)point.X / screen.Width, (double)point.Y / screen.Height);
    }

    public static ReplayAction Press(DeviceKey key) => new() { Kind = ReplayActionKind.Key, Key = key };

    public static ReplayAction Type(string text) => new() { Kind = ReplayActionKind.Text, Text = text };

    public static ReplayAction Back() => new() { Kind = ReplayActionKind.Back };

    public static ReplayAction Home() => new() { Kind = ReplayActionKind.Home };

    public static ReplayAction Wait(TimeSpan duration) => new() { Kind = ReplayActionKind.Wait, DurationMs = (int)duration.TotalMilliseconds };
}
