namespace AutoGameKit.Vision.Models;

/// <summary>
/// A known screen ("main menu", "battle", "reward popup"...) recognised by its marker templates.
/// A full screenshot can be a marker too: give it the screenshot resolution as
/// <see cref="TemplateImage.SourceResolution"/> and it is compared against the whole screen.
/// </summary>
public sealed record ScreenDefinition
{
    /// <summary>Screen name, returned by recognition.</summary>
    public required string Name { get; init; }

    /// <summary>Templates that must ALL be found for the screen to match.</summary>
    public required IReadOnlyList<TemplateImage> Markers { get; init; }
}
