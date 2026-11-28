namespace AutoGameKit.Android.Models;

/// <summary>Settings shared by every Android device of one <c>AdbDeviceProvider</c>.</summary>
public sealed record AndroidDeviceOptions
{
    /// <summary>
    /// Full path of adb.exe. Null uses <c>adb.exe</c> from PATH. The path belongs to the provider (and
    /// its devices and scrcpy sessions); providers with different paths can coexist. Note that all adb
    /// clients of one machine talk to the same adb server (port 5037): mixing adb versions makes the
    /// newer client restart the server.
    /// </summary>
    public string? AdbPath { get; init; }

    /// <summary>
    /// True streams the screen and injects input through scrcpy (fast capture, real touch events).
    /// False uses plain adb commands (<c>screencap</c>, <c>input</c>): slower but needs nothing else on the device.
    /// </summary>
    public bool UseScrcpy { get; init; }

    /// <summary>How long to wait for scrcpy to connect and decode its first frame.</summary>
    public TimeSpan ScrcpyStartTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>scrcpy only: how long one capture waits for a decoded frame.</summary>
    public TimeSpan CaptureTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Upper bound of a single adb command; a hung adb is killed after this.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
