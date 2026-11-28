using System.Drawing;

namespace AutoGameKit.Windows.Models;

/// <summary>
/// How device pixels (frame pixels) relate to the client coordinates of the input window.
/// </summary>
/// <param name="Region">Part of the raw capture that becomes the frame (the whole capture, or the input window when cropping).</param>
/// <param name="ClientInCapture">Client area of the input window inside the raw capture, in capture pixels.</param>
/// <param name="ClientSize">Client size of the input window in its own coordinates (what mouse messages use).</param>
internal readonly record struct CaptureMapping(Rectangle Region, RectangleF ClientInCapture, Size ClientSize)
{
    /// <summary>Size of the frames, i.e. the device coordinate space.</summary>
    public Size FrameSize => Region.Size;

    /// <summary>
    /// Converts a device point to client coordinates: shift by the frame region and the client offset,
    /// then scale by client size / client size in the capture (DPI virtualization makes them differ).
    /// </summary>
    public Point ToClient(Point devicePoint)
    {
        double x = devicePoint.X + Region.X - ClientInCapture.X;
        double y = devicePoint.Y + Region.Y - ClientInCapture.Y;
        double scaleX = ClientInCapture.Width > 0 ? ClientSize.Width / (double)ClientInCapture.Width : 1;
        double scaleY = ClientInCapture.Height > 0 ? ClientSize.Height / (double)ClientInCapture.Height : 1;
        // Sample at the pixel center so scale 1 maps n to n.
        return new Point((int)Math.Floor((x + 0.5) * scaleX), (int)Math.Floor((y + 0.5) * scaleY));
    }
}
