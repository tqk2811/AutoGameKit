using System.Drawing;
using AutoGameKit.Vision.Enums;

namespace AutoGameKit.Vision.Models;

/// <summary>
/// A template image to look for on screen, as a "Find image" command stores it in the project.
/// </summary>
public sealed record TemplateImage
{
    /// <summary>Path of the image relative to the project's <c>assets/</c> folder, e.g. <c>battle/ok.png</c>.</summary>
    public required string Path { get; init; }

    /// <summary>
    /// Where to search, in <see cref="SourceResolution"/> coordinates (or screen coordinates when no
    /// source resolution is known). Null searches the whole screen.
    /// </summary>
    public Rectangle? SearchRegion { get; init; }

    /// <summary>
    /// Screen resolution the template was cropped at. Null falls back to the crop metadata in
    /// <c>crops/</c>; when neither is known the template is matched at its own size.
    /// </summary>
    public Size? SourceResolution { get; init; }

    /// <summary>Minimum match score in [0, 1] (normalized correlation coefficient).</summary>
    public double Threshold { get; init; } = 0.9;

    /// <summary>
    /// Extra size multipliers tried on top of the resolution scale, e.g. <c>[0.9, 1.0, 1.1]</c> to tolerate
    /// UI that does not scale exactly with the screen. Null tries only <c>1.0</c>.
    /// </summary>
    public IReadOnlyList<double>? ScaleSteps { get; init; }

    /// <summary>How the template is resized when the screen resolution differs from <see cref="SourceResolution"/>.</summary>
    public ScaleMode ScaleMode { get; init; } = ScaleMode.Uniform;

    /// <summary>
    /// Match on grayscale copies (about 3x less work). Faster, but colors that differ only in hue look alike:
    /// keep false when the template must tell such colors apart.
    /// </summary>
    public bool Grayscale { get; init; }

    /// <summary>
    /// Coarse-to-fine search: first match screen and template downscaled by this factor (0 &lt; f &lt; 1, e.g. 0.5),
    /// then refine each candidate at full size around its position. Much faster on large screens; templates
    /// smaller than a few pixels at the coarse size are searched at full size. Null searches at full size only.
    /// </summary>
    public double? CoarseFactor { get; init; }
}
