using System.Drawing;
using AutoGameKit.Android.Helpers;
using AutoGameKit.Android.Interfaces;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Android;

/// <summary>
/// An Android device driven over adb, optionally with scrcpy for capture and input.
/// Created by <see cref="AdbDeviceProvider.OpenAsync"/>; owns its channel (and the scrcpy session).
/// </summary>
public sealed class AndroidDevice : IAndroidDevice
{
    private readonly AdbCommandRunner _runner;
    private readonly IAndroidChannel _channel;
    private int _disposed;

    internal AndroidDevice(DeviceInfo info, AdbCommandRunner runner, IAndroidChannel channel)
    {
        Info = info;
        _runner = runner;
        _channel = channel;
    }

    public DeviceInfo Info { get; }

    public bool IsAlive => Volatile.Read(ref _disposed) == 0;

    // Not raised yet: dead devices are only detected through IsAlive.
    public event EventHandler? Disconnected { add { } remove { } }

    public async Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (_channel.ScreenSize is Size known)
            return known;
        string wmSize = await _runner.ShellAsync("wm size", cancellationToken);
        Size natural = AdbOutputParser.ParseWmSize(wmSize)
            ?? throw new AndroidDeviceException(Info.Id, $"Cannot read screen size from 'wm size': {wmSize.Trim()}");
        string input = await _runner.ShellAsync("dumpsys input", cancellationToken);
        return AdbOutputParser.ApplyRotation(natural, AdbOutputParser.ParseSurfaceOrientation(input));
    }

    public async Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        Bitmap bitmap = await _channel.CaptureAsync(cancellationToken);
        return new Frame(bitmap, Info.Key);
    }

    public Task TapAsync(Point point, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _channel.TapAsync(point, cancellationToken);
    }

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _channel.LongPressAsync(point, duration, cancellationToken);
    }

    public Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _channel.SwipeAsync(from, to, duration, cancellationToken);
    }

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _channel.KeyAsync(AndroidKeyCodes.Get(key), cancellationToken);
    }

    public Task InputTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ThrowIfDisposed();
        return _channel.InputTextAsync(text, cancellationToken);
    }

    public Task BackAsync(CancellationToken cancellationToken = default) => KeyAsync(DeviceKey.Back, cancellationToken);

    public Task HomeAsync(CancellationToken cancellationToken = default) => KeyAsync(DeviceKey.AppHome, cancellationToken);

    public async Task StartAppAsync(string packageName, string? activity = null, CancellationToken cancellationToken = default)
    {
        ValidatePackageName(packageName);
        ThrowIfDisposed();
        if (activity is null)
        {
            // monkey resolves the launcher activity, so callers only need the package name.
            string output = await _runner.ShellAsync($"monkey -p {packageName} -c android.intent.category.LAUNCHER 1", cancellationToken);
            if (output.Contains("No activities found", StringComparison.OrdinalIgnoreCase))
                throw new AndroidDeviceException(Info.Id, $"Package {packageName} has no launcher activity (is it installed?).");
        }
        else
        {
            ValidatePackageName(activity);
            string output = await _runner.ShellAsync($"am start -n {packageName}/{activity}", cancellationToken);
            if (output.Contains("Error", StringComparison.Ordinal))
                throw new AndroidDeviceException(Info.Id, $"am start failed: {output.Trim()}");
        }
    }

    public async Task StopAppAsync(string packageName, CancellationToken cancellationToken = default)
    {
        ValidatePackageName(packageName);
        ThrowIfDisposed();
        await _runner.ShellAsync($"am force-stop {packageName}", cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await _channel.DisposeAsync();
    }

    /// <summary>Package and activity names go into a shell command line: allow only their legal characters.</summary>
    private static void ValidatePackageName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '$'))
            throw new ArgumentException($"Invalid package or activity name '{name}'.", nameof(name));
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed != 0, this);
}
