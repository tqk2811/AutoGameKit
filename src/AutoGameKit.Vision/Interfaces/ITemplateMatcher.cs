using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision.Interfaces;

/// <summary>Template matching behind the "Find image" and "Find all images" commands. Thread-safe.</summary>
public interface ITemplateMatcher
{
    /// <summary>Best match of the template, or null when nothing reaches its threshold.</summary>
    MatchResult? Find(SearchImage image, TemplateImage template);

    /// <summary>
    /// Every non-overlapping match reaching the template threshold, best score first.
    /// </summary>
    /// <param name="maxResults">Stops after this many results.</param>
    IReadOnlyList<MatchResult> FindAll(SearchImage image, TemplateImage template, int maxResults = int.MaxValue);
}
