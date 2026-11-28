using System.Drawing;
using AutoGameKit.Windows.Helpers;
using AutoGameKit.Windows.Interfaces;
using TqkLibrary.WinApi;
using TqkLibrary.WinApi.Enums;

namespace AutoGameKit.Windows.Captures;

/// <summary>
/// GDI capture of the whole window rectangle (frame included) through TqkLibrary.WinApi.
/// <para>
/// Not TqkLibrary.WindowCapture's HdcCapture: in PrintWindow mode it sizes the image to the client
/// area but draws the window from its outer corner, so the right and bottom of the client area are
/// cut off (seen with WindowCapture 1.0.8).
/// </para>
/// </summary>
internal sealed class GdiFrameSource : IWindowFrameSource
{
    private readonly nint _hwnd;
    private readonly CaptureType _type;

    public GdiFrameSource(nint hwnd, CaptureType type)
    {
        _hwnd = hwnd;
        _type = type;
    }

    // GDI sizes the image with GetWindowRect of the calling thread's DPI context and the window draws
    // itself in its own context: run both in the window's context so they agree. For a DPI virtualized
    // window the image is then in its logical pixels (CaptureGeometry handles the scale).
    public Size Size
    {
        get
        {
            using DpiScope scope = DpiScope.OfWindow(_hwnd);
            return NativeMethods.GetWindowScreenRect(_hwnd)?.Size ?? Size.Empty;
        }
    }

    public Bitmap? Capture()
    {
        using DpiScope scope = DpiScope.OfWindow(_hwnd);
        return _hwnd.Capture(_type);
    }

    public void Dispose()
    {
    }
}
