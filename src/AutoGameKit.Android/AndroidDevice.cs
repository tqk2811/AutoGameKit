using System.Drawing;
using AutoGameKit.Android.Helpers;
using AutoGameKit.Android.Interfaces;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Helpers;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Android;

/// <summary>
/// An Android device driven over adb, optionally with scrcpy for capture and input.
/// Created by <see cref="AdbDeviceProvider.OpenAsync"/>; owns its channel (and the scrcpy session).
/// <para>
/// Coordinates: input points, <see cref="Frame.Size"/> of <see cref="CaptureAsync"/> and
/// <see cref="GetScreenSizeAsync"/> are one pixel space, also when the display is rotated: the
/// channel's size when it knows one (scrcpy video size), else the display size rotated as the display
/// currently is.
/// </para>
/// <para>
/// Dispose waits for running operations (and cancels them) before closing the channel; operations
/// started after dispose throw <see cref="ObjectDisposedException"/>.
/// </para>
/// </summary>
public sealed class AndroidDevice : IAndroidDevice
{
    private readonly AdbCommandRunner _runner;
    private readonly IAndroidChannel _channel;
    private readonly DeviceOperationGate _gate;
    private int _disconnected;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;

    internal AndroidDevice(DeviceInfo info, AdbCommandRunner runner, IAndroidChannel channel)
    {
        Info = info;
        _runner = runner;
        _channel = channel;
        _gate = new DeviceOperationGate(this);
        _runner.DeviceLost += OnConnectionLost;
        _channel.Disconnected += OnConnectionLost;
    }

    public DeviceInfo Info { get; }

    public bool IsAlive => !_gate.IsClosed && !_runner.IsDeviceLost && _channel.IsAlive;

    public event EventHandler? Disconnected;

    public async Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        if (_channel.ScreenSize is Size known)
            return known;
        string wmSize = await _runner.ShellAsync("wm size", op.Token);
        Size natural = AdbOutputParser.ParseWmSize(wmSize)
            ?? throw new AndroidDeviceException(Info.Id, $"Cannot read screen size from 'wm size': {wmSize.Trim()}");
        string display = await _runner.ShellAsync("dumpsys display", op.Token);
        return AdbOutputParser.ApplyRotation(natural, AdbOutputParser.ParseDisplayOrientation(display));
    }

    public async Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        Bitmap bitmap = await _channel.CaptureAsync(op.Token);
        return new Frame(bitmap, Info.Key);
    }

    public async Task TapAsync(Point point, CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _channel.TapAsync(point, op.Token);
    }

    public async Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _channel.LongPressAsync(point, duration, op.Token);
    }

    public async Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _channel.SwipeAsync(from, to, duration, op.Token);
    }

    public async Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default)
    {
        int code = AndroidKeyCodes.Get(key);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _channel.KeyAsync(code, op.Token);
    }

    public async Task InputTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _channel.InputTextAsync(text, op.Token);
    }

    public Task BackAsync(CancellationToken cancellationToken = default) => KeyAsync(DeviceKey.Back, cancellationToken);

    public Task HomeAsync(CancellationToken cancellationToken = default) => KeyAsync(DeviceKey.AppHome, cancellationToken);

    public async Task StartAppAsync(string packageName, string? activity = null, CancellationToken cancellationToken = default)
    {
        ValidatePackageName(packageName);
        if (activity is not null)
            ValidatePackageName(activity);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        if (activity is null)
        {
            // monkey resolves the launcher activity, so callers only need the package name.
            string output = await _runner.ShellAsync($"monkey -p {packageName} -c android.intent.category.LAUNCHER 1", op.Token);
            if (output.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
                throw new AndroidDeviceException(Info.Id, $"Package {packageName} has no launcher activity (is it installed?).");
        }
        else
        {
            string output = await _runner.ShellAsync($"am start -n {packageName}/{activity}", op.Token);
            if (output.Contains("Error", StringComparison.Ordinal))
                throw new AndroidDeviceException(Info.Id, $"am start failed: {output.Trim()}");
        }
    }

    public async Task StopAppAsync(string packageName, CancellationToken cancellationToken = default)
    {
        ValidatePackageName(packageName);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        await _runner.ShellAsync($"am force-stop {packageName}", op.Token);
    }

    public async Task<string?> GetForegroundAppAsync(CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        string output = await _runner.ShellAsync("dumpsys activity activities", op.Token);
        return AdbOutputParser.ParseResumedPackage(output);
    }

    public async Task<bool> IsAppRunningAsync(string packageName, CancellationToken cancellationToken = default)
    {
        ValidatePackageName(packageName);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        // pidof exits 1 when nothing matches: that is an answer, not a failure.
        string output = await _runner.ShellAsync($"pidof {packageName} || true", op.Token);
        return AdbOutputParser.HasPid(output);
    }

    public async Task<string> ShellAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        return await _runner.ShellAsync(command, op.Token);
    }

    /// <summary>Every call waits for the same, complete dispose (gate drained, channel disposed).</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeLock)
            _disposeTask ??= DisposeCoreAsync();
        return new ValueTask(_disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        await _gate.CloseAsync();
        _runner.DeviceLost -= OnConnectionLost;
        _channel.Disconnected -= OnConnectionLost;
        await _channel.DisposeAsync();
    }

    private void OnConnectionLost(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _disconnected, 1) == 0 && !_gate.IsClosed)
            RaiseDisconnectedOnThreadPool();
    }

    // Not inside the operation that noticed the loss: that one still holds the gate.
    private void RaiseDisconnectedOnThreadPool()
        => ThreadPool.QueueUserWorkItem(static device =>
        {
            try
            {
                device.Disconnected?.Invoke(device, EventArgs.Empty);
            }
            catch (Exception)
            {
                // A throwing handler must not take the process down from a pool thread.
            }
        }, this, preferLocal: false);

    /// <summary>
    /// Package and activity names go into a shell command line unquoted: allow only characters that
    /// are legal in them and inert for <c>sh</c> (so no <c>$</c> of nested class names).
    /// </summary>
    private static void ValidatePackageName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_'))
            throw new ArgumentException($"Invalid package or activity name '{name}'.", nameof(name));
    }
}
