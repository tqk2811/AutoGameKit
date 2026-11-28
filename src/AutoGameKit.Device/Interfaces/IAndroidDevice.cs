namespace AutoGameKit.Device.Interfaces;

/// <summary>
/// Android specific actions. Declared here (not in the Android project) so the Runtime can test a
/// device for these capabilities without referencing the Android implementation.
/// </summary>
public interface IAndroidDevice : IDevice
{
    Task BackAsync(CancellationToken cancellationToken = default);

    Task HomeAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts an app by package name; <paramref name="activity"/> null launches the default launcher activity.</summary>
    Task StartAppAsync(string packageName, string? activity = null, CancellationToken cancellationToken = default);

    /// <summary>Force-stops an app.</summary>
    Task StopAppAsync(string packageName, CancellationToken cancellationToken = default);

    /// <summary>Package name of the app in the foreground (resumed activity); null when none (e.g. screen locked).</summary>
    Task<string?> GetForegroundAppAsync(CancellationToken cancellationToken = default);

    /// <summary>True when the app has a running process (<c>pidof</c>, Android 7+).</summary>
    Task<bool> IsAppRunningAsync(string packageName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Escape hatch: runs <paramref name="command"/> in the device shell (<c>adb shell</c>) and returns
    /// stdout. The command reaches the device <c>sh</c> unchanged, so quote it for <c>sh</c>. A non-zero
    /// exit code throws (append <c>|| true</c> to accept failures).
    /// </summary>
    Task<string> ShellAsync(string command, CancellationToken cancellationToken = default);
}
