using System.Drawing;
using AutoGameKit.Core.Extensions;

namespace AutoGameKit.Vision.Models;

/// <summary>One place where a template was found, in screen (device pixel) coordinates.</summary>
/// <param name="Bounds">Area covered by the (scaled) template.</param>
/// <param name="Score">Match score in [0, 1].</param>
/// <param name="Scale">Horizontal size factor applied to the template (1 = original size).</param>
public sealed record MatchResult(Rectangle Bounds, double Score, double Scale)
{
    /// <summary>Center of <see cref="Bounds"/>, the usual point to tap.</summary>
    public Point Center => Bounds.Center();
}
