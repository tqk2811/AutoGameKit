using System.Drawing;

namespace AutoGameKit.Windows.Helpers;

/// <summary>
/// Converts between captured image pixels (the device coordinate space) and window client
/// coordinates (what mouse messages expect). Capture methods differ: some return only the client
/// area, others the whole window with its frame.
/// </summary>
internal static class CaptureGeometry
{
    /// <summary>
    /// Position of the client area's top-left corner inside the captured image.
    /// </summary>
    /// <param name="captureSize">Size of the captured image.</param>
    /// <param name="client">Client area in screen coordinates.</param>
    /// <param name="window">Window rectangle (GetWindowRect) in screen coordinates.</param>
    /// <param name="visibleFrame">Visible frame bounds (DWM extended frame) in screen coordinates, if known.</param>
    public static Point GetClientOffset(Size captureSize, Rectangle client, Rectangle window, Rectangle? visibleFrame)
    {
        if (captureSize == client.Size)
            return Point.Empty;
        if (visibleFrame is Rectangle frame && captureSize == frame.Size)
            return new Point(client.X - frame.X, client.Y - frame.Y);
        if (captureSize == window.Size)
            return new Point(client.X - window.X, client.Y - window.Y);

        // Unknown layout: assume equal left/right/bottom borders and the rest on top (title bar).
        int border = Math.Max(0, (captureSize.Width - client.Width) / 2);
        int top = Math.Max(0, captureSize.Height - client.Height - border);
        return new Point(border, top);
    }

    public static Point ToClient(Point devicePoint, Point clientOffset)
        => new(devicePoint.X - clientOffset.X, devicePoint.Y - clientOffset.Y);
}
