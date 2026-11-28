using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision;

/// <inheritdoc cref="IScreenRecognizer"/>
public sealed class ScreenRecognizer : IScreenRecognizer
{
    private readonly ITemplateMatcher _matcher;

    public ScreenRecognizer(ITemplateMatcher matcher)
    {
        _matcher = matcher ?? throw new ArgumentNullException(nameof(matcher));
    }

    public ScreenMatch? Recognize(SearchImage image, IEnumerable<ScreenDefinition> screens)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(screens);

        ScreenMatch? best = null;
        foreach (ScreenDefinition screen in screens)
        {
            ScreenMatch? match = Match(image, screen);
            if (match is not null && (best is null || match.Score > best.Score))
                best = match;
        }
        return best;
    }

    private ScreenMatch? Match(SearchImage image, ScreenDefinition screen)
    {
        if (screen.Markers.Count == 0)
            return null;

        List<MatchResult> markers = new(screen.Markers.Count);
        foreach (TemplateImage marker in screen.Markers)
        {
            MatchResult? found = _matcher.Find(image, marker);
            if (found is null)
                return null;
            markers.Add(found);
        }
        return new ScreenMatch(screen, markers.Min(x => x.Score), markers);
    }
}
