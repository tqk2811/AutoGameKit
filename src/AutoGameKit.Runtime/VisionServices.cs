using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;
using AutoGameKit.Vision.Ocr.Interfaces;

namespace AutoGameKit.Runtime;

/// <summary>
/// Vision services the recognition commands use; a missing one makes its commands fail (they throw).
/// All of them must be thread-safe: every session shares them.
/// </summary>
public sealed record VisionServices
{
    public ITemplateMatcher? Matcher { get; init; }

    public IScreenRecognizer? ScreenRecognizer { get; init; }

    public IPixelColorMatcher? PixelColor { get; init; }

    public IOcrEngine? Ocr { get; init; }

    /// <summary>
    /// Screens known by name for "recognize screen" and "wait screen", added to the ones declared in the
    /// project setting <c>screens</c> (<c>{"name": ["template.png", ...]}</c>).
    /// </summary>
    public IReadOnlyList<ScreenDefinition> Screens { get; init; } = [];

    public static VisionServices None { get; } = new();
}
