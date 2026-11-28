using System.Drawing;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Helpers;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Windows.Captures;
using AutoGameKit.Windows.Enums;
using AutoGameKit.Windows.Helpers;
using AutoGameKit.Windows.Inputs;
using AutoGameKit.Windows.Interfaces;
using AutoGameKit.Windows.Models;
using TqkLibrary.WinApi.Enums;
using TqkLibrary.WinApi.Helpers;

namespace AutoGameKit.Windows;

/// <summary>
/// A top-level window used as a device. Captures with GDI (TqkLibrary.WinApi) or Windows Graphics
/// Capture (TqkLibrary.WindowCapture) and sends input as posted window messages (default) or real
/// <c>SendInput</c> events (<see cref="WindowDeviceOptions.InputMode"/>). Input can target a child
/// window (<see cref="WindowDeviceOptions.Child"/>), frames are then cropped to that child.
/// <para>
/// Coordinates are frame pixels. They are converted to the input window's client coordinates with
/// offset and scale, measured in physical pixels, so DPI virtualized windows (system scaling != 100%)
/// are hit where the frame shows them.
/// </para>
/// <para>
/// Owns the capture object it creates. Dispose waits for running operations (and cancels them) before
/// freeing it; operations started after dispose throw <see cref="ObjectDisposedException"/>.
/// </para>
/// </summary>
public sealed class WindowDevice : IDevice
{
    private readonly WindowHelper _window;
    private readonly WindowHelper _target;
    private readonly IWindowFrameSource _capture;
    private readonly IWindowInputSender _input;
    private readonly WindowDeviceOptions _options;
    private readonly DeviceOperationGate _gate;
    // Native capture objects are not documented as thread safe: one capture at a time per window.
    // Never disposed: it is only waited asynchronously (no wait handle), and dispose drains the gate
    // instead, so nobody can be holding it when the device goes away.
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private readonly object _disposeLock = new();
    private Task? _disposeTask;
    private int _disconnected;

    private WindowDevice(DeviceInfo info, WindowHelper window, WindowHelper target, IWindowFrameSource capture, WindowDeviceOptions options)
    {
        Info = info;
        _window = window;
        _target = target;
        _capture = capture;
        _options = options;
        _gate = new DeviceOperationGate(this);
        _input = options.InputMode switch
        {
            WindowInputMode.PostMessage => new PostMessageInputSender(target.WindowHandle, info.Id),
            WindowInputMode.SendInput => new SendInputSender(target.WindowHandle, info.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.InputMode, null),
        };
    }

    public DeviceInfo Info { get; }

    /// <summary>The opened top-level window.</summary>
    public nint Handle => _window.WindowHandle;

    /// <summary>The window receiving input: <see cref="Handle"/>, or the selected child window.</summary>
    public nint InputHandle => _target.WindowHandle;

    public bool IsAlive => !_gate.IsClosed && _window.IsWindow && _target.IsWindow;

    public event EventHandler? Disconnected;

    internal static WindowDevice Open(DeviceInfo info, nint hwnd, WindowDeviceOptions options)
    {
        WindowHelper window = new(hwnd);
        if (!window.IsWindow)
            throw new WindowDeviceException(info.Id, "Window no longer exists.");
        WindowHelper target = options.Child is WindowChildSelector selector
            ? FindChild(window, selector) ?? throw new WindowDeviceException(info.Id, $"No child window matches {selector}.")
            : window;
        IWindowFrameSource capture = options.CaptureMode switch
        {
            WindowCaptureMode.PrintWindow => new GdiFrameSource(hwnd, CaptureType.PrintWindow),
            WindowCaptureMode.BitBlt => new GdiFrameSource(hwnd, CaptureType.BitBlt),
            WindowCaptureMode.GraphicsCapture => GraphicsCaptureFrameSource.TryCreate(hwnd)
                ?? throw new WindowDeviceException(info.Id, "Windows Graphics Capture cannot attach to the window."),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.CaptureMode, null),
        };
        return new WindowDevice(info, window, target, capture, options);
    }

    public Task<Size> GetScreenSizeAsync(CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        return Task.FromResult(GetMapping(_capture.Size).FrameSize);
    }

    public async Task<Frame> CaptureAsync(CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        await _captureLock.WaitAsync(op.Token);
        try
        {
            Bitmap bitmap = _capture.Capture()
                ?? throw new WindowDeviceException(Info.Id, "Capture returned no image (window minimized or not rendered yet).");
            CaptureMapping mapping = GetMapping(bitmap.Size);
            if (mapping.Region.Size == bitmap.Size)
                return new Frame(bitmap, Info.Key);
            using (bitmap)
                return new Frame(bitmap.Clone(mapping.Region, bitmap.PixelFormat), Info.Key);
        }
        finally
        {
            _captureLock.Release();
        }
    }

    public Task TapAsync(Point point, CancellationToken cancellationToken = default)
        => PressAsync(point, _options.TapHoldTime, cancellationToken);

    public Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken = default)
        => PressAsync(point, duration, cancellationToken);

    public async Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        CaptureMapping mapping = GetMapping(_capture.Size);
        await _input.SwipeAsync(mapping.ToClient(from), mapping.ToClient(to), duration, _options.SwipeStep, op.Token);
    }

    public async Task KeyAsync(DeviceKey key, CancellationToken cancellationToken = default)
    {
        WindowsKeyCodes.VirtualKey vk = WindowsKeyCodes.Get(key);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        await _input.KeyAsync(vk, WindowsKeyCodes.GetChar(key), op.Token);
    }

    public async Task InputTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        await _input.TextAsync(text, _options.TextCharDelay, op.Token);
    }

    /// <summary>Every call waits for the same, complete dispose (gate drained, capture disposed).</summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeLock)
            _disposeTask ??= DisposeCoreAsync();
        return new ValueTask(_disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        await _gate.CloseAsync();
        _capture.Dispose();
    }

    private async Task PressAsync(Point point, TimeSpan hold, CancellationToken cancellationToken)
    {
        using DeviceOperationGate.Operation op = _gate.Enter(cancellationToken);
        EnsureWindowAlive();
        Point client = GetMapping(_capture.Size).ToClient(point);
        await _input.PressAsync(client, hold, op.Token);
    }

    /// <summary>Measures the windows in physical pixels and maps <paramref name="captureSize"/> onto the input window.</summary>
    private CaptureMapping GetMapping(Size captureSize)
    {
        using DpiScope scope = DpiScope.PerMonitorV2();
        Rectangle topClient = NativeMethods.GetClientScreenRect(Handle) ?? throw Gone();
        Rectangle window = NativeMethods.GetWindowScreenRect(Handle) ?? topClient;
        Rectangle targetClient = InputHandle == Handle ? topClient : NativeMethods.GetClientScreenRect(InputHandle) ?? throw Gone();
        Size targetClientSize = NativeMethods.GetClientSize(InputHandle) ?? throw Gone();
        return CaptureGeometry.Map(captureSize, topClient, window, _window.GetArea(), targetClient, targetClientSize,
            cropToTarget: InputHandle != Handle);
    }

    private static WindowHelper? FindChild(WindowHelper window, WindowChildSelector selector)
        => window.AllChildrenWindows.FirstOrDefault(child =>
            (selector.ClassName is null || string.Equals(child.ClassName, selector.ClassName, StringComparison.OrdinalIgnoreCase))
            && (selector.TitleContains is null || child.Title.Contains(selector.TitleContains, StringComparison.OrdinalIgnoreCase)));

    private void EnsureWindowAlive()
    {
        if (!_window.IsWindow || !_target.IsWindow)
            throw Gone();
    }

    private WindowDeviceException Gone()
    {
        if (Interlocked.Exchange(ref _disconnected, 1) == 0)
        {
            // Not inside the operation that noticed it: that one still holds the gate.
            ThreadPool.QueueUserWorkItem(static device =>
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
        }
        return new WindowDeviceException(Info.Id, "Window no longer exists.");
    }
}
