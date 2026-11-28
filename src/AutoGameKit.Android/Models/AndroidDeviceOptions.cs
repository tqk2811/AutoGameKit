namespace AutoGameKit.Android.Models;

/// <summary>Settings shared by every Android device of one <c>AdbDeviceProvider</c>.</summary>
public sealed record AndroidDeviceOptions
{
    /// <summary>
    /// Full path of adb.exe. Null uses <c>adb.exe</c> from PATH.
    /// Note: TqkLibrary.AdbDotNet keeps the adb path in a process wide static, so the last provider
    /// created decides it for every provider.
    /// </summary>
    public string? AdbPath { get; init; }

    /// <summary>
    /// True streams the screen and injects input through scrcpy (fast capture, real touch events).
    /// False uses plain adb commands (<c>screencap</c>, <c>input</c>): slower but needs nothing else on the device.
    /// </summary>
    public bool UseScrcpy { get; init; }

    /// <summary>How long to wait for scrcpy to connect and decode its first frame.</summary>
    public TimeSpan ScrcpyStartTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Upper bound of a single adb command; a hung adb is killed after this.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
