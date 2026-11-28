using System.Drawing;

namespace AutoGameKit.Core.Extensions;

/// <summary>Small geometry helpers shared by devices and vision.</summary>
public static class GeometryExtensions
{
    /// <summary>Center point of a rectangle (rounded down).</summary>
    public static Point Center(this Rectangle rectangle)
        => new(rectangle.X + rectangle.Width / 2, rectangle.Y + rectangle.Height / 2);

    /// <summary>
    /// Maps a point from one resolution to another, e.g. a point found on a template captured at
    /// 1280x720 onto a device running at 1920x1080.
    /// </summary>
    public static Point Scale(this Point point, Size from, Size to)
    {
        if (from.Width <= 0 || from.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(from), from, "Source size must be positive.");
        return new Point(
            (int)Math.Round((double)point.X * to.Width / from.Width),
            (int)Math.Round((double)point.Y * to.Height / from.Height));
    }

    /// <summary>True when the point lies inside a screen of the given size.</summary>
    public static bool IsInside(this Point point, Size size)
        => point.X >= 0 && point.Y >= 0 && point.X < size.Width && point.Y < size.Height;
}
