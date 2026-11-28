using System.Drawing;
using System.Text.Json.Serialization;

namespace AutoGameKit.Vision.Models;

/// <summary>
/// How a template in <c>assets/</c> was cropped, stored as JSON in <c>crops/&lt;template path&gt;.json</c>
/// (e.g. <c>crops/battle/ok.png.json</c> for <c>assets/battle/ok.png</c>). Lets the tool re-crop or
/// rescale the template when the device resolution changes.
/// </summary>
public sealed record CropMetadata
{
    /// <summary>Full screenshot the template was cut from, relative to <c>crops/</c>. Optional.</summary>
    public string? SourceImage { get; init; }

    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }

    /// <summary>Screen width at capture time.</summary>
    public required int SourceWidth { get; init; }

    /// <summary>Screen height at capture time.</summary>
    public required int SourceHeight { get; init; }

    /// <summary>Crop area in the source screenshot.</summary>
    [JsonIgnore]
    public Rectangle Region => new(X, Y, Width, Height);

    /// <summary>Screen resolution at capture time.</summary>
    [JsonIgnore]
    public Size SourceResolution => new(SourceWidth, SourceHeight);
}
