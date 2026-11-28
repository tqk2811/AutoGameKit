using System.Drawing;
using AutoGameKit.Windows.Models;

namespace AutoGameKit.Windows.Helpers;

/// <summary>
/// Works out where the input window's client area lies inside a captured image. Capture methods
/// differ: some return only the client area, others the whole window with its frame, and GDI capture
/// of a DPI-virtualized window returns its logical (smaller) size while Graphics Capture returns
/// physical pixels. All rectangles passed in are physical screen pixels (taken in a
/// <see cref="DpiScope.PerMonitorV2"/> scope).
/// </summary>
internal static class CaptureGeometry
{
    /// <param name="captureSize">Size of the raw captured image (of the top-level window).</param>
    /// <param name="topClient">Client area of the captured top-level window.</param>
    /// <param name="window">Window rectangle (GetWindowRect) of the captured top-level window.</param>
    /// <param name="visibleFrame">Visible frame bounds (DWM extended frame), if known.</param>
    /// <param name="targetClient">Client area of the input window (the top-level window or a child of it).</param>
    /// <param name="targetClientSize">Client size of the input window in its own coordinates.</param>
    /// <param name="cropToTarget">True makes frames the input window's client area only.</param>
    public static CaptureMapping Map(
        Size captureSize,
        Rectangle topClient,
        Rectangle window,
        Rectangle? visibleFrame,
        Rectangle targetClient,
        Size targetClientSize,
        bool cropToTarget)
    {
        if (captureSize.Width <= 0 || captureSize.Height <= 0)
        {
            // Nothing captured yet (Graphics Capture before its first frame): assume the capture is
            // exactly the input window's client area.
            Rectangle region = new(Point.Empty, targetClient.Size);
            return new CaptureMapping(region, region, targetClientSize);
        }

        (Rectangle source, double scaleX, double scaleY) = FindCapturedRect(captureSize, topClient, window, visibleFrame);
        RectangleF clientInCapture = new(
            (float)((targetClient.X - source.X) * scaleX),
            (float)((targetClient.Y - source.Y) * scaleY),
            (float)(targetClient.Width * scaleX),
            (float)(targetClient.Height * scaleY));
        Rectangle full = new(Point.Empty, captureSize);
        Rectangle frameRegion = cropToTarget ? Rectangle.Intersect(full, Rectangle.Round(clientInCapture)) : full;
        if (frameRegion.Width <= 0 || frameRegion.Height <= 0)
            frameRegion = full;
        return new CaptureMapping(frameRegion, clientInCapture, targetClientSize);
    }

    /// <summary>
    /// Finds which screen rectangle the capture shows and at what scale: same size first, then the
    /// same shape scaled (DPI virtualized GDI capture), client area before frame before window.
    /// </summary>
    private static (Rectangle Source, double ScaleX, double ScaleY) FindCapturedRect(
        Size captureSize, Rectangle topClient, Rectangle window, Rectangle? visibleFrame)
    {
        Rectangle[] candidates = visibleFrame is Rectangle frame ? [topClient, frame, window] : [topClient, window];
        foreach (Rectangle candidate in candidates)
        {
            if (candidate.Size == captureSize)
                return (candidate, 1, 1);
        }
        foreach (Rectangle candidate in candidates)
        {
            if (candidate.Width <= 0 || candidate.Height <= 0)
                continue;
            double scaleX = captureSize.Width / (double)candidate.Width;
            double scaleY = captureSize.Height / (double)candidate.Height;
            // Same shape: both axes scaled alike (within rounding of one pixel).
            if (Math.Abs(candidate.Height * scaleX - captureSize.Height) <= 1.5 && Math.Abs(scaleX - scaleY) < 0.02)
                return (candidate, scaleX, scaleY);
        }

        // Unknown layout: assume equal left/right/bottom borders around the client area and the rest
        // on top (title bar), at scale 1.
        int border = Math.Max(0, (captureSize.Width - topClient.Width) / 2);
        int top = Math.Max(0, captureSize.Height - topClient.Height - border);
        return (new Rectangle(topClient.X - border, topClient.Y - top, captureSize.Width, captureSize.Height), 1, 1);
    }
}
