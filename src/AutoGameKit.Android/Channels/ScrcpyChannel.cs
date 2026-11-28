using System.Drawing;
using AutoGameKit.Android.Interfaces;
using TqkLibrary.Scrcpy;
using TqkLibrary.Scrcpy.Configs;
using TqkLibrary.Scrcpy.Enums;

namespace AutoGameKit.Android.Channels;

/// <summary>
/// Screen and input through a scrcpy session (video stream decoded on the PC, control socket for input).
/// Owns the <see cref="Scrcpy"/> instance it creates.
/// </summary>
internal sealed class ScrcpyChannel : IAndroidChannel
{
    private static readonly TimeSpan FramePollInterval = TimeSpan.FromMilliseconds(50);

    private readonly Scrcpy _scrcpy;
    private readonly string _deviceId;

    private ScrcpyChannel(string deviceId)
    {
        _deviceId = deviceId;
        _scrcpy = new Scrcpy(deviceId);
    }

    public Size? ScreenSize => _scrcpy.IsConnected && _scrcpy.ScreenSize is { Width: > 0, Height: > 0 } size ? size : null;

    /// <summary>Starts scrcpy on the device and waits for the first decoded frame.</summary>
    public static async Task<ScrcpyChannel> StartAsync(string deviceId, string? adbPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ScrcpyChannel channel = new(deviceId);
        try
        {
            ScrcpyConfig config = CreateConfig(adbPath, timeout);
            // Scrcpy.Connect only exists as a blocking call (push server, open sockets, start decoder);
            // run it on the thread pool so parallel device opens do not serialize.
            bool connected = await Task.Run(() => channel._scrcpy.Connect(config), cancellationToken);
            if (!connected)
                throw new AndroidDeviceException(deviceId, "scrcpy failed to connect.");
            using Bitmap first = await channel.WaitFrameAsync(timeout, cancellationToken);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    public Task<Bitmap> CaptureAsync(CancellationToken cancellationToken)
        => WaitFrameAsync(TimeSpan.FromSeconds(5), cancellationToken);

    public Task TapAsync(Point point, CancellationToken cancellationToken)
        => _scrcpy.Control.TapAsync(point, cancellationToken: cancellationToken);

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken)
        => _scrcpy.Control.TapAsync(point, ToMilliseconds(duration), cancellationToken);

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken)
        => _scrcpy.Control.SwipeAsync(from, to, ToMilliseconds(duration), cancellationToken: cancellationToken);

    public Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken)
        => _scrcpy.Control.KeyAsync((AndroidKeyCode)androidKeyCode, cancellationToken: cancellationToken);

    public Task InputTextAsync(string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (text.Length > 0 && !_scrcpy.Control.InjectText(text))
            throw new AndroidDeviceException(_deviceId, "scrcpy failed to inject text.");
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _scrcpy.Stop();
        _scrcpy.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>The decoder has no frame until the device sends one; poll until it does.</summary>
    private async Task<Bitmap> WaitFrameAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (!_scrcpy.IsConnected)
                throw new AndroidDeviceException(_deviceId, "scrcpy is disconnected.");
            Bitmap? bitmap = _scrcpy.GetScreenShot();
            if (bitmap is not null)
                return bitmap;
            if (DateTime.UtcNow >= deadline)
                throw new AndroidDeviceException(_deviceId, $"scrcpy produced no frame within {timeout}.");
            await Task.Delay(FramePollInterval, cancellationToken);
        }
    }

    private static ScrcpyConfig CreateConfig(string? adbPath, TimeSpan timeout)
    {
        ScrcpyDeployConfig deploy = new() { ConnectionTimeout = (int)timeout.TotalMilliseconds };
        if (adbPath is not null)
            deploy.AdbPath = adbPath;
        return new ScrcpyConfig
        {
            ClientConfig = new ClientConfig
            {
                HwType = FFmpegAVHWDeviceType.AV_HWDEVICE_TYPE_NONE,
                IsUseD3D11ForConvert = false,
                IsUseD3D11ForUiRender = false,
            },
            DeployConfig = deploy,
            ServerConfig = new ScrcpyServerConfig
            {
                IsVideo = true,
                IsControl = true,
                AudioConfig = null,
                CameraConfig = null,
                VideoSource = VideoSource.Display,
                // Unique id per session: several devices (or several runs) must not share a socket name.
                SCID = Random.Shared.Next(1, int.MaxValue),
            },
        };
    }

    private static int ToMilliseconds(TimeSpan duration) => (int)Math.Clamp(duration.TotalMilliseconds, 1, int.MaxValue);
}
