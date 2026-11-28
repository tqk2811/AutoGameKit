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
    private readonly TimeSpan _captureTimeout;
    private int _lost;
    private volatile bool _stopping;

    private ScrcpyChannel(string deviceId, TimeSpan captureTimeout)
    {
        _deviceId = deviceId;
        _captureTimeout = captureTimeout;
        _scrcpy = new Scrcpy(deviceId);
        _scrcpy.OnDisconnect += OnScrcpyDisconnect;
    }

    /// <summary>
    /// Decoded video size. This is the coordinate space of both <see cref="CaptureAsync"/> and input:
    /// scrcpy sends every touch with this size and the server maps it to the display, rotation included.
    /// </summary>
    public Size? ScreenSize => _scrcpy.IsConnected && _scrcpy.ScreenSize is { Width: > 0, Height: > 0 } size ? size : null;

    public bool IsAlive => Volatile.Read(ref _lost) == 0;

    public event EventHandler? Disconnected;

    /// <summary>Starts scrcpy on the device and waits for the first decoded frame.</summary>
    /// <param name="adbPath">adb executable scrcpy uses to deploy its server (same as the provider's).</param>
    public static async Task<ScrcpyChannel> StartAsync(
        string deviceId, string adbPath, TimeSpan startTimeout, TimeSpan captureTimeout, CancellationToken cancellationToken)
    {
        ScrcpyChannel channel = new(deviceId, captureTimeout);
        try
        {
            ScrcpyConfig config = CreateConfig(adbPath, startTimeout);
            // Scrcpy.Connect only exists as a blocking call (push server, open sockets, start decoder);
            // run it on the thread pool so parallel device opens do not serialize. No token on Task.Run:
            // once started, Connect always runs to the end, and the channel is disposed only after it.
            Task<bool> connect = Task.Run(() => channel._scrcpy.Connect(config), CancellationToken.None);
            bool connected;
            try
            {
                connected = await connect.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Disposing while Connect still runs would free native state under it.
                await WaitIgnoringErrorsAsync(connect);
                throw;
            }
            if (!connected)
                throw new AndroidDeviceException(deviceId, "scrcpy failed to connect.");
            using Bitmap first = await channel.WaitFrameAsync(startTimeout, cancellationToken);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    public Task<Bitmap> CaptureAsync(CancellationToken cancellationToken)
        => WaitFrameAsync(_captureTimeout, cancellationToken);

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
        _stopping = true;
        _scrcpy.OnDisconnect -= OnScrcpyDisconnect;
        _scrcpy.Stop();
        _scrcpy.Dispose();
        return ValueTask.CompletedTask;
    }

    private void OnScrcpyDisconnect(ScrcpyDisconnectSource source)
    {
        // Our own Stop also ends the session: that is a dispose, not a lost device.
        if (_stopping || Interlocked.Exchange(ref _lost, 1) != 0)
            return;
        Disconnected?.Invoke(this, EventArgs.Empty);
    }

    private static async Task WaitIgnoringErrorsAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception)
        {
        }
    }

    /// <summary>The decoder has no frame until the device sends one; poll until it does.</summary>
    private async Task<Bitmap> WaitFrameAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (!IsAlive || !_scrcpy.IsConnected)
                throw new AndroidDeviceException(_deviceId, "scrcpy is disconnected.");
            Bitmap? bitmap = _scrcpy.GetScreenShot();
            if (bitmap is not null)
                return bitmap;
            if (DateTime.UtcNow >= deadline)
                throw new AndroidDeviceException(_deviceId, $"scrcpy produced no frame within {timeout}.");
            await Task.Delay(FramePollInterval, cancellationToken);
        }
    }

    private static ScrcpyConfig CreateConfig(string adbPath, TimeSpan timeout)
    {
        ScrcpyDeployConfig deploy = new() { ConnectionTimeout = (int)timeout.TotalMilliseconds, AdbPath = adbPath };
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
