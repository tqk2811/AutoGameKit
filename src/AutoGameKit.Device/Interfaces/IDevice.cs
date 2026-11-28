using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device.Interfaces;

/// <summary>
/// One controllable screen: an Android device or a Windows window.
/// <para>
/// All coordinates are device pixels, the same space as <see cref="Frame.Size"/> of
/// <see cref="CaptureAsync"/>. A device is meant to be driven by one session at a time (one run of a
/// graph); implementations make each call safe to run concurrently with other devices, not with
/// itself from several sessions.
/// </para>
/// </summary>
public interface IDevice : IAsyncDisposable
{
    DeviceInfo Info { get; }

    /// <summary>
    /// False once the device is known to be gone (window closed, adb connection or scrcpy session lost)
    /// or disposed. A dead device never comes back: open a new one. <c>DeviceManager.OpenAsync</c>
    /// replaces a dead device automatically.
    /// </summary>
    bool IsAlive { get; }

    /// <summary>
    /// Raised at most once, when the device notices it is gone (<see cref="IsAlive"/> turns false for a
    /// reason other than dispose). Raised on a thread pool thread, never inside a device operation, so a
    /// handler may call back into the device. Handlers must not block, and must not wait synchronously
    /// for the dispose of this device (dispose waits for running operations, not for handlers).
    /// </summary>
    event EventHandler? Disconnected;

    /// <summary>Current screen size in device pixels (may change on rotation or window resize).</summary>
    Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default);

    /// <summary>Captures the screen. The caller owns the returned frame.</summary>
    Task<Frame> CaptureAsync(CancellationToken cancellationToken = default);

    Task TapAsync(Point point, CancellationToken cancellationToken = default);

    Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default);

    Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default);

    /// <summary>Presses and releases one key.</summary>
    /// <exception cref="NotSupportedException">The device cannot send this key.</exception>
    Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default);

    /// <summary>Types text into the focused input.</summary>
    Task InputTextAsync(string text, CancellationToken cancellationToken = default);
}
