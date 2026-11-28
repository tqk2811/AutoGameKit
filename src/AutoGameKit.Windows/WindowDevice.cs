using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Windows.Captures;
using AutoGameKit.Windows.Enums;
using AutoGameKit.Windows.Helpers;
using AutoGameKit.Windows.Interfaces;
using AutoGameKit.Windows.Models;
using TqkLibrary.WinApi.Enums;
using TqkLibrary.WinApi.Helpers;

namespace AutoGameKit.Windows;

/// <summary>
/// A top-level window used as a device. Captures with GDI (TqkLibrary.WinApi) or Windows Graphics
/// Capture (TqkLibrary.WindowCapture) and sends input as
/// posted window messages, so the window does not need focus and the real mouse/keyboard stay free
/// (several windows can be driven at the same time).
/// <para>Owns the capture object it creates.</para>
/// </summary>
public sealed class WindowDevice : IDevice
{
    private readonly WindowHelper _window;
    private readonly IWindowFrameSource _capture;
    private readonly WindowDeviceOptions _options;
    // Native capture objects are not documented as thread safe: one capture at a time per window.
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private int _disposed;

    private WindowDevice(DeviceInfo info, WindowHelper window, IWindowFrameSource capture, WindowDeviceOptions options)
    {
        Info = info;
        _window = window;
        _capture = capture;
        _options = options;
    }

    public DeviceInfo Info { get; }

    public bool IsAlive => Volatile.Read(ref _disposed) == 0 && _window.IsWindow;

    // Not raised yet: dead devices are only detected through IsAlive.
    public event EventHandler? Disconnected { add { } remove { } }

    public nint Handle => _window.WindowHandle;

    internal static WindowDevice Open(DeviceInfo info, nint hwnd, WindowDeviceOptions options)
    {
        WindowHelper window = new(hwnd);
        if (!window.IsWindow)
            throw new WindowDeviceException(info.Id, "Window no longer exists.");
        IWindowFrameSource capture = options.CaptureMode switch
        {
            WindowCaptureMode.PrintWindow => new GdiFrameSource(hwnd, CaptureType.PrintWindow),
            WindowCaptureMode.BitBlt => new GdiFrameSource(hwnd, CaptureType.BitBlt),
            WindowCaptureMode.GraphicsCapture => GraphicsCaptureFrameSource.TryCreate(hwnd)
                ?? throw new WindowDeviceException(info.Id, "Windows Graphics Capture cannot attach to the window."),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.CaptureMode, null),
        };
        return new WindowDevice(info, window, capture, options);
    }

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Task.FromResult(GetCaptureSize());
    }

    public async Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureWindowAlive();
        await _captureLock.WaitAsync(cancellationToken);
        try
        {
            Bitmap bitmap = _capture.Capture()
                ?? throw new WindowDeviceException(Info.Id, "Capture returned no image (window minimized or not rendered yet).");
            return new Frame(bitmap, Info.Key);
        }
        finally
        {
            _captureLock.Release();
        }
    }

    public async Task TapAsync(Point point, CancellationToken cancellationToken = default)
    {
        await PressAsync(point, _options.TapHoldTime, cancellationToken);
    }

    public async Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await PressAsync(point, duration, cancellationToken);
    }

    public async Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureWindowAlive();
        Point offset = GetClientOffset();
        Point start = CaptureGeometry.ToClient(from, offset);
        Point end = CaptureGeometry.ToClient(to, offset);
        int steps = Math.Max(1, (int)(duration / _options.SwipeStep));

        Post(NativeMethods.WM_LBUTTONDOWN, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(start));
        try
        {
            for (int i = 1; i < steps; i++)
            {
                await Task.Delay(_options.SwipeStep, cancellationToken);
                Point p = new(start.X + (end.X - start.X) * i / steps, start.Y + (end.Y - start.Y) * i / steps);
                Post(NativeMethods.WM_MOUSEMOVE, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(p));
            }
            await Task.Delay(_options.SwipeStep, cancellationToken);
        }
        finally
        {
            // Always release the button, even on cancellation, so the window is not left dragging.
            Post(NativeMethods.WM_MOUSEMOVE, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(end));
            Post(NativeMethods.WM_LBUTTONUP, 0, NativeMethods.MakeMouseLParam(end));
        }
    }

    public Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        WindowsKeyCodes.VirtualKey vk = WindowsKeyCodes.Get(key);
        EnsureWindowAlive();
        Post(NativeMethods.WM_KEYDOWN, vk.Code, NativeMethods.MakeKeyLParam(vk.Code, vk.Extended, keyUp: false));
        // Posted messages skip TranslateMessage, so printable keys also need their WM_CHAR.
        if (WindowsKeyCodes.GetChar(key) is char c)
            Post(NativeMethods.WM_CHAR, c, NativeMethods.MakeKeyLParam(vk.Code, vk.Extended, keyUp: false));
        Post(NativeMethods.WM_KEYUP, vk.Code, NativeMethods.MakeKeyLParam(vk.Code, vk.Extended, keyUp: true));
        return Task.CompletedTask;
    }

    /// <summary>Sends each UTF-16 unit as WM_CHAR (posted, so the window gets them in order).</summary>
    public async Task InputTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ThrowIfDisposed();
        EnsureWindowAlive();
        foreach (char c in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Post(NativeMethods.WM_CHAR, c, 1);
            if (_options.TextCharDelay > TimeSpan.Zero)
                await Task.Delay(_options.TextCharDelay, cancellationToken);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return ValueTask.CompletedTask;
        _capture.Dispose();
        _captureLock.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task PressAsync(Point point, TimeSpan hold, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        EnsureWindowAlive();
        Point client = CaptureGeometry.ToClient(point, GetClientOffset());
        nint lParam = NativeMethods.MakeMouseLParam(client);
        Post(NativeMethods.WM_MOUSEMOVE, 0, lParam);
        Post(NativeMethods.WM_LBUTTONDOWN, NativeMethods.MK_LBUTTON, lParam);
        try
        {
            await Task.Delay(hold, cancellationToken);
        }
        finally
        {
            Post(NativeMethods.WM_LBUTTONUP, 0, lParam);
        }
    }

    private Size GetCaptureSize()
    {
        Size size = _capture.Size;
        if (size.Width > 0 && size.Height > 0)
            return size;
        // Graphics Capture reports no size before its first frame; the client area is the best guess.
        return NativeMethods.GetClientScreenRect(Handle)?.Size
            ?? throw new WindowDeviceException(Info.Id, "Window no longer exists.");
    }

    private Point GetClientOffset()
    {
        Rectangle client = NativeMethods.GetClientScreenRect(Handle)
            ?? throw new WindowDeviceException(Info.Id, "Window no longer exists.");
        Rectangle window = NativeMethods.GetWindowScreenRect(Handle) ?? client;
        return CaptureGeometry.GetClientOffset(GetCaptureSize(), client, window, _window.GetArea());
    }

    private void Post(uint message, nuint wParam, nint lParam)
    {
        if (_window.PostMessage(message, wParam, lParam) == 0)
            throw new WindowDeviceException(Info.Id, $"PostMessage 0x{message:X4} failed (window closed?).");
    }

    private void EnsureWindowAlive()
    {
        if (!_window.IsWindow)
            throw new WindowDeviceException(Info.Id, "Window no longer exists.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed != 0, this);
}
