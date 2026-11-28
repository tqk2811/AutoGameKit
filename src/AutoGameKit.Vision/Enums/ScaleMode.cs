namespace AutoGameKit.Vision.Enums;

/// <summary>
/// How a template cropped at one screen resolution is resized for another.
/// Search regions and points always follow each axis proportionally; a future anchor option
/// (UI pinned to an edge or the center) would change that mapping, not the template size.
/// </summary>
public enum ScaleMode
{
    /// <summary>
    /// Same factor on both axes, <c>min(width ratio, height ratio)</c>: UI keeps its shape when the aspect
    /// ratio changes (the usual behaviour of game UI). The default.
    /// </summary>
    Uniform,

    /// <summary>Each axis by its own ratio: for content that is stretched to fill the screen.</summary>
    Stretch,
}
