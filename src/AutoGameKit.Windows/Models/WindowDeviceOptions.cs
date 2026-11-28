using AutoGameKit.Windows.Enums;

namespace AutoGameKit.Windows.Models;

/// <summary>Settings of a <c>WindowDeviceProvider</c> and the window devices it opens.</summary>
public sealed record WindowDeviceOptions
{
    public WindowCaptureMode CaptureMode { get; init; } = WindowCaptureMode.PrintWindow;

    /// <summary>How input is delivered; see <see cref="WindowInputMode"/>.</summary>
    public WindowInputMode InputMode { get; init; } = WindowInputMode.PostMessage;

    /// <summary>
    /// Null drives the top-level window itself. Otherwise input goes to the selected child window and
    /// frames are cropped to that child's client area (the device coordinate space becomes the child's
    /// area). The top-level window is still what gets captured, so Graphics Capture works too.
    /// </summary>
    public WindowChildSelector? Child { get; init; }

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
