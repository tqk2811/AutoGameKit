using AutoGameKit.Windows.Enums;

namespace AutoGameKit.Windows.Models;

/// <summary>Settings of a <c>WindowDeviceProvider</c> and the window devices it opens.</summary>
public sealed record WindowDeviceOptions
{
    public WindowCaptureMode CaptureMode { get; init; } = WindowCaptureMode.PrintWindow;

    /// <summary>Only list windows whose title contains this text (case-insensitive). Null lists all.</summary>
    public string? TitleContains { get; init; }

    /// <summary>Only list windows of this process (name without <c>.exe</c>, case-insensitive). Null lists all.</summary>
    public string? ProcessName { get; init; }

    /// <summary>Time between button down and up of a tap.</summary>
    public TimeSpan TapHoldTime { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Interval between mouse move messages of a swipe.</summary>
    public TimeSpan SwipeStep { get; init; } = TimeSpan.FromMilliseconds(10);

    /// <summary>Interval between characters of <c>InputTextAsync</c>.</summary>
    public TimeSpan TextCharDelay { get; init; } = TimeSpan.FromMilliseconds(5);
}
