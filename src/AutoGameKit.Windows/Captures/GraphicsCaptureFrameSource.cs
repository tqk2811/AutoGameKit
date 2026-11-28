using System.Drawing;
using AutoGameKit.Windows.Interfaces;
using TqkLibrary.WindowCapture.Captures;

namespace AutoGameKit.Windows.Captures;

/// <summary>Windows Graphics Capture through TqkLibrary.WindowCapture. Owns the native capture object.</summary>
internal sealed class GraphicsCaptureFrameSource : IWindowFrameSource
{
    private readonly WinrtGraphicCapture _capture;

    private GraphicsCaptureFrameSource(WinrtGraphicCapture capture)
    {
        _capture = capture;
    }

    /// <summary>Attaches to the window; null when Graphics Capture cannot capture it.</summary>
    public static GraphicsCaptureFrameSource? TryCreate(nint hwnd)
    {
        WinrtGraphicCapture capture = new();
        if (capture.InitWindow(hwnd))
            return new GraphicsCaptureFrameSource(capture);
        capture.Dispose();
        return null;
    }

    public Size Size => _capture.Size;

    public Bitmap? Capture() => _capture.Capture();

    public void Dispose() => _capture.Dispose();
}
