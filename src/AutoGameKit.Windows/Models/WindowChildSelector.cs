namespace AutoGameKit.Windows.Models;

/// <summary>
/// Picks a descendant window of the opened top-level window as the target of input and the area of
/// frames (e.g. the render child of an emulator such as LDPlayer). The first descendant matching every
/// non-null criterion wins.
/// </summary>
public sealed record WindowChildSelector
{
    /// <summary>Exact window class name (case-insensitive), e.g. <c>RenderWindow</c>.</summary>
    public string? ClassName { get; init; }

    /// <summary>Text the child's title must contain (case-insensitive).</summary>
    public string? TitleContains { get; init; }
}
