using System.Drawing;
using AutoGameKit.Core.Extensions;
using AutoGameKit.Vision.Interfaces;

namespace AutoGameKit.Vision;

/// <inheritdoc cref="IPixelColorMatcher"/>
public sealed class PixelColorMatcher : IPixelColorMatcher
{
    public Color GetColor(SearchImage image, Point point, Size? sourceResolution = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        Point target = sourceResolution is { } from ? point.Scale(from, image.Size) : point;
        if (!target.IsInside(image.Size))
            throw new ArgumentOutOfRangeException(nameof(point), point, $"Point is outside the {image.Size.Width}x{image.Size.Height} image.");

        byte[,,] data = image.Image.Data;
        return Color.FromArgb(data[target.Y, target.X, 2], data[target.Y, target.X, 1], data[target.Y, target.X, 0]);
    }

    public bool IsMatch(SearchImage image, Point point, Color expected, int tolerance = 10, Size? sourceResolution = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        Color actual = GetColor(image, point, sourceResolution);
        return Math.Abs(actual.R - expected.R) <= tolerance
            && Math.Abs(actual.G - expected.G) <= tolerance
            && Math.Abs(actual.B - expected.B) <= tolerance;
    }
}
