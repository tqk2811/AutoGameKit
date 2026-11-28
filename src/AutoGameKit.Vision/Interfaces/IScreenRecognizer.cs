using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision.Interfaces;

/// <summary>"Which screen is this?" behind the "Recognise screen" command. Thread-safe.</summary>
public interface IScreenRecognizer
{
    /// <summary>
    /// The screen whose markers are all found with the highest <see cref="ScreenMatch.Score"/>,
    /// or null when no screen matches.
    /// </summary>
    ScreenMatch? Recognize(SearchImage image, IEnumerable<ScreenDefinition> screens);
}
