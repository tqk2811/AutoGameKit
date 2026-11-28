using System.Drawing;

namespace AutoGameKit.Vision.Interfaces;

/// <summary>Pixel color checks behind the "Compare pixel color" command. Thread-safe.</summary>
public interface IPixelColorMatcher
{
    /// <summary>Color at a point.</summary>
    /// <param name="point">Point in <paramref name="sourceResolution"/> coordinates, or screen coordinates when null.</param>
    /// <exception cref="ArgumentOutOfRangeException">The (scaled) point is outside the image.</exception>
    Color GetColor(SearchImage image, Point point, Size? sourceResolution = null);

    /// <summary>True when every RGB channel at the point is within <paramref name="tolerance"/> of the expected color.</summary>
    bool IsMatch(SearchImage image, Point point, Color expected, int tolerance = 10, Size? sourceResolution = null);
}
