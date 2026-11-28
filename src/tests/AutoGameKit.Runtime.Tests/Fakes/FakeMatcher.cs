using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>Template matcher answering from a table: template path to the matches it "finds".</summary>
public sealed class FakeMatcher : ITemplateMatcher
{
    public ConcurrentDictionary<string, IReadOnlyList<MatchResult>> Results { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<TemplateImage> Requests { get; } = new();

    public void Show(string template, params Rectangle[] bounds)
        => Results[template] = bounds.Select(x => new MatchResult(x, 0.95, 1)).ToList();

    public void Hide(string template) => Results.TryRemove(template, out _);

    public MatchResult? Find(SearchImage image, TemplateImage template) => FindAll(image, template, 1).FirstOrDefault();

    public IReadOnlyList<MatchResult> FindAll(SearchImage image, TemplateImage template, int maxResults = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(image);
        Requests.Enqueue(template);
        return Results.TryGetValue(template.Path, out IReadOnlyList<MatchResult>? found) ? found.Take(maxResults).ToList() : [];
    }
}
