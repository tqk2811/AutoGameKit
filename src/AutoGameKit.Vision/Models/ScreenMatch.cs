namespace AutoGameKit.Vision.Models;

/// <summary>A recognised screen.</summary>
/// <param name="Screen">The matching definition.</param>
/// <param name="Score">Lowest marker score, the weakest evidence for this screen.</param>
/// <param name="Markers">Best match of each marker, in the order of <see cref="ScreenDefinition.Markers"/>.</param>
public sealed record ScreenMatch(ScreenDefinition Screen, double Score, IReadOnlyList<MatchResult> Markers);
