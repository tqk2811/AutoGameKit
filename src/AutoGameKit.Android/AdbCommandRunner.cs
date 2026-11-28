using System.ComponentModel;
using System.Drawing;
using AutoGameKit.Android.Models;

namespace AutoGameKit.Android;

/// <summary>
/// Runs adb commands for one device: turns timeouts and non-zero exit codes into
/// <see cref="AndroidDeviceException"/> and reports when adb says the device is gone.
/// The <see cref="AdbClient"/> is shared, not owned.
/// </summary>
internal sealed class AdbCommandRunner
{
    private readonly AdbClient _client;
    // adb's own messages (not the device shell's) when the serial is unknown, the device dropped off,
    // or it lost authorization.
    private readonly string[] _deviceLostMessages;
    private int _lost;

    public AdbCommandRunner(AdbClient client, string deviceId)
    {
        _client = client;
        DeviceId = deviceId;
        _deviceLostMessages = [$"device '{deviceId}' not found", "error: device offline", "error: device unauthorized", "error: no devices/emulators found"];
    }

    public string DeviceId { get; }

    /// <summary>True once adb reported that the device is no longer reachable.</summary>
    public bool IsDeviceLost => Volatile.Read(ref _lost) != 0;

    /// <summary>Raised once, the first time adb reports the device is no longer reachable.</summary>
    public event EventHandler? DeviceLost;

    /// <summary>
    /// Runs <paramref name="command"/> in the device shell (<c>adb -s id shell</c>) and returns stdout.
    /// <paramref name="command"/> is passed as one argument, so only device <c>sh</c> quoting applies.
    /// </summary>
    public async Task<string> ShellAsync(string command, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        AdbResult result = await RunAsync(["-s", DeviceId, "shell", command], command, cancellationToken);
        return result.StdoutText;
    }

    /// <summary>Runs <c>adb exec-out screencap -p</c> and decodes the PNG.</summary>
    public async Task<Bitmap> ScreencapAsync(CancellationToken cancellationToken)
    {
        AdbResult result = await RunAsync(["-s", DeviceId, "exec-out", "screencap", "-p"], "exec-out screencap -p", cancellationToken);
        if (result.Stdout.Length == 0)
            throw new AndroidDeviceException(DeviceId, "screencap returned no data.");
        try
        {
            using MemoryStream stream = new(result.Stdout);
            // Image.FromStream keeps reading the stream lazily; copy into a standalone bitmap.
            using Image image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (ArgumentException ex)
        {
            throw new AndroidDeviceException(DeviceId, "screencap output is not an image.", ex);
        }
    }

    private async Task<AdbResult> RunAsync(IReadOnlyList<string> arguments, string description, CancellationToken cancellationToken)
    {
        AdbResult result;
        try
        {
            result = await _client.RunAsync(arguments, cancellationToken);
        }
        catch (TimeoutException ex)
        {
            throw new AndroidDeviceException(DeviceId, $"adb '{description}' timed out after {_client.Timeout}.", ex);
        }
        catch (Win32Exception ex)
        {
            throw new AndroidDeviceException(DeviceId, $"Cannot start adb '{_client.AdbPath}': {ex.Message}", ex);
        }
        if (result.ExitCode != 0)
        {
            string stderr = result.Stderr.Trim();
            if (_deviceLostMessages.Any(m => stderr.Contains(m, StringComparison.OrdinalIgnoreCase))
                && Interlocked.Exchange(ref _lost, 1) == 0)
            {
                DeviceLost?.Invoke(this, EventArgs.Empty);
            }
            throw new AndroidDeviceException(DeviceId, $"adb '{description}' exited with {result.ExitCode}: {stderr}");
        }
        return result;
    }
}
