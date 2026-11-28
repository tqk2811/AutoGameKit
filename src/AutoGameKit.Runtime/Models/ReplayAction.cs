using System.Drawing;
using System.Text.Json.Serialization;
using AutoGameKit.Device.Enums;
using AutoGameKit.Runtime.Enums;

namespace AutoGameKit.Runtime.Models;

/// <summary>
/// One device action of a stuck resolution, plain data so the Agent can store it with the situation and
/// replay it later on another device (points are rescaled from <see cref="StuckResolution.ScreenWidth"/>
/// and <see cref="StuckResolution.ScreenHeight"/> to the current screen).
/// </summary>
public sealed record ReplayAction
{
    [JsonConverter(typeof(JsonStringEnumConverter<ReplayActionKind>))]
    public required ReplayActionKind Kind { get; init; }

    /// <summary>Point of a tap/long press, start of a swipe.</summary>
    public int X { get; init; }

    public int Y { get; init; }

    /// <summary>End of a swipe.</summary>
    public int ToX { get; init; }

    public int ToY { get; init; }

    /// <summary>Long press/swipe duration or wait time, in milliseconds.</summary>
    public int DurationMs { get; init; }

    /// <summary>Key of a <see cref="ReplayActionKind.Key"/> action.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DeviceKey>))]
    public DeviceKey? Key { get; init; }

    /// <summary>Text of a <see cref="ReplayActionKind.Text"/> action.</summary>
    public string? Text { get; init; }

    public static ReplayAction Tap(Point point) => new() { Kind = ReplayActionKind.Tap, X = point.X, Y = point.Y };

    public static ReplayAction LongPress(Point point, TimeSpan duration)
        => new() { Kind = ReplayActionKind.LongPress, X = point.X, Y = point.Y, DurationMs = (int)duration.TotalMilliseconds };

    public static ReplayAction Swipe(Point from, Point to, TimeSpan duration)
        => new() { Kind = ReplayActionKind.Swipe, X = from.X, Y = from.Y, ToX = to.X, ToY = to.Y, DurationMs = (int)duration.TotalMilliseconds };

    public static ReplayAction Press(DeviceKey key) => new() { Kind = ReplayActionKind.Key, Key = key };

    public static ReplayAction Type(string text) => new() { Kind = ReplayActionKind.Text, Text = text };

    public static ReplayAction Back() => new() { Kind = ReplayActionKind.Back };

    public static ReplayAction Home() => new() { Kind = ReplayActionKind.Home };

    public static ReplayAction Wait(TimeSpan duration) => new() { Kind = ReplayActionKind.Wait, DurationMs = (int)duration.TotalMilliseconds };
}
