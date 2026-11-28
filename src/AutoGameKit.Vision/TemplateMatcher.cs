using System.Drawing;
using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;
using Emgu.CV;
using Emgu.CV.Structure;
using TqkLibrary.Automation.Images;

namespace AutoGameKit.Vision;

/// <summary>
/// Template matching on top of <see cref="OpenCvHelper"/> (normalized correlation coefficient),
/// rescaling templates and search regions from the resolution they were cropped at to the current screen.
/// <para>Thread-safe: holds no per-call state; templates come from a shared <see cref="TemplateStore"/>.</para>
/// </summary>
public sealed class TemplateMatcher : ITemplateMatcher
{
    /// <summary>Margin added around a scaled search region so rounding does not cut the template off.</summary>
    private const int _regionMargin = 2;

    /// <summary>Two results overlapping more than this (intersection over union) are the same hit.</summary>
    private const double _overlapLimit = 0.3;

    private static readonly IReadOnlyList<double> _defaultScaleSteps = [1.0];

    private readonly TemplateStore _store;

    public TemplateMatcher(TemplateStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public MatchResult? Find(SearchImage image, TemplateImage template)
        => Search(image, template, findAll: false, maxResults: 1).FirstOrDefault();

    public IReadOnlyList<MatchResult> FindAll(SearchImage image, TemplateImage template, int maxResults = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResults);
        return Search(image, template, findAll: true, maxResults);
    }

    private List<MatchResult> Search(SearchImage image, TemplateImage template, bool findAll, int maxResults)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(template);

        Size? source = template.SourceResolution ?? _store.GetCropMetadata(template.Path)?.SourceResolution;
        double scaleX = source is { } sx ? (double)image.Size.Width / sx.Width : 1.0;
        double scaleY = source is { } sy ? (double)image.Size.Height / sy.Height : 1.0;

        Rectangle region = GetRegion(image.Size, template.SearchRegion, scaleX, scaleY);
        if (region.Width <= 0 || region.Height <= 0)
            return [];

        Size originalSize = _store.GetSize(template.Path);
        List<MatchResult> candidates = [];
        // A view on the shared image: no copy and no ROI change, so parallel searches do not interfere.
        using Image<Bgr, byte> view = image.Image.GetSubRect(region);
        foreach (double step in template.ScaleSteps ?? _defaultScaleSteps)
        {
            Size size = new(
                (int)Math.Round(originalSize.Width * scaleX * step),
                (int)Math.Round(originalSize.Height * scaleY * step));
            if (size.Width < 1 || size.Height < 1 || size.Width > region.Width || size.Height > region.Height)
                continue;

            Image<Bgr, byte> scaled = _store.GetImage(template.Path, size);
            foreach (OpenCvFindResult hit in OpenCvHelper.FindTemplates(view, scaled, template.Threshold, findAll))
            {
                // OpenCvHelper reports the center as location + size / 2.
                Point location = new(hit.Point.X - size.Width / 2 + region.X, hit.Point.Y - size.Height / 2 + region.Y);
                candidates.Add(new MatchResult(new Rectangle(location, size), hit.Percent, (double)size.Width / originalSize.Width));
            }
        }
        return SuppressOverlaps(candidates, maxResults);
    }

    private static Rectangle GetRegion(Size imageSize, Rectangle? searchRegion, double scaleX, double scaleY)
    {
        Rectangle full = new(Point.Empty, imageSize);
        if (searchRegion is not { } r)
            return full;

        Rectangle scaled = Rectangle.FromLTRB(
            (int)Math.Floor(r.Left * scaleX) - _regionMargin,
            (int)Math.Floor(r.Top * scaleY) - _regionMargin,
            (int)Math.Ceiling(r.Right * scaleX) + _regionMargin,
            (int)Math.Ceiling(r.Bottom * scaleY) + _regionMargin);
        return Rectangle.Intersect(full, scaled);
    }

    /// <summary>Keeps the best result of each group of overlapping hits (several scale steps hit the same spot).</summary>
    private static List<MatchResult> SuppressOverlaps(List<MatchResult> candidates, int maxResults)
    {
        List<MatchResult> kept = [];
        foreach (MatchResult candidate in candidates.OrderByDescending(x => x.Score))
        {
            if (kept.Count >= maxResults)
                break;
            if (!kept.Any(k => Overlap(k.Bounds, candidate.Bounds) > _overlapLimit))
                kept.Add(candidate);
        }
        return kept;
    }

    private static double Overlap(Rectangle a, Rectangle b)
    {
        Rectangle i = Rectangle.Intersect(a, b);
        if (i.IsEmpty)
            return 0;
        double inter = (double)i.Width * i.Height;
        return inter / ((double)a.Width * a.Height + (double)b.Width * b.Height - inter);
    }
}
