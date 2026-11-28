using System.Drawing;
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

    public Size Size => NativeMethods.GetWindowScreenRect(_hwnd)?.Size ?? Size.Empty;

    public Bitmap? Capture() => _hwnd.Capture(_type);

    public void Dispose()
    {
    }
}
