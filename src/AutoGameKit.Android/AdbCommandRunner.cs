using System.Drawing;
using TqkLibrary.AdbDotNet;

namespace AutoGameKit.Android;

/// <summary>
/// Runs adb commands for one device: applies the command timeout, honours cancellation and turns a
/// non-zero exit code into <see cref="AndroidDeviceException"/>.
/// </summary>
internal sealed class AdbCommandRunner
{
    private readonly Adb _adb;
    private readonly TimeSpan _timeout;

    public AdbCommandRunner(string deviceId, TimeSpan timeout)
    {
        DeviceId = deviceId;
        _adb = new Adb(deviceId);
        _timeout = timeout;
    }

    public string DeviceId { get; }

    /// <summary>Runs <c>adb -s id shell &lt;arguments&gt;</c> and returns stdout.</summary>
    public async Task<string> ShellAsync(string arguments, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunAsync(_adb.Shell.BuildShellCommand(arguments), arguments, cancellationToken);
        return result.Stdout();
    }

    /// <summary>Runs <c>adb exec-out screencap -p</c> and decodes the PNG.</summary>
    public async Task<Bitmap> ScreencapAsync(CancellationToken cancellationToken)
    {
        const string arguments = "exec-out screencap -p";
        ProcessResult result = await RunAsync(_adb.BuildAdbDeviceCommand(arguments), arguments, cancellationToken);
        using MemoryStream stream = result.StdoutStream();
        if (stream.Length == 0)
            throw new AndroidDeviceException(DeviceId, "screencap returned no data.");
        try
        {
            // Bitmap.FromStream keeps reading the stream lazily; copy into a standalone bitmap.
            using Image image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (ArgumentException ex)
        {
            throw new AndroidDeviceException(DeviceId, "screencap output is not an image.", ex);
        }
    }

    private async Task<ProcessResult> RunAsync(ProcessCommand command, string arguments, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        ProcessResult result;
        try
        {
            result = await command.ExecuteAsync(timeout.Token, throwIfCancel: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AndroidDeviceException(DeviceId, $"adb '{arguments}' timed out after {_timeout}.");
        }
        if (result.ExitCode != 0)
            throw new AndroidDeviceException(DeviceId, $"adb '{arguments}' exited with {result.ExitCode}: {result.Stderr().Trim()}");
        return result;
    }
}
