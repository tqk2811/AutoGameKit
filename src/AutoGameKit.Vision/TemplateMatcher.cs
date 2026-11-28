using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Vision.Enums;
using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

    /// <summary>Aspect ratios differing by more than this (relative) are logged: the template may not match.</summary>
    private const double _aspectTolerance = 0.02;

    /// <summary>Coarse matching on downscaled images scores lower: candidates are kept from threshold minus this.</summary>
    private const double _coarseThresholdMargin = 0.2;

    /// <summary>Below this side length (coarse pixels) a coarse search is meaningless and is skipped.</summary>
    private const int _minCoarseSide = 8;

    /// <summary>A coarse template whose pixel standard deviation is below this is flat: correlation is meaningless.</summary>
    private const double _flatStdDev = 1.0;

    /// <summary>Size limit of the warned-once set: when full it is cleared, so at worst a warning repeats.</summary>
    private const int _maxAspectWarnings = 1024;

    /// <summary>Upper bound of coarse candidates refined by <see cref="FindAll"/>.</summary>
    private const int _maxCoarseCandidates = 256;

    private static readonly IReadOnlyList<double> _defaultScaleSteps = [1.0];

    private readonly TemplateStore _store;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(string Path, Size Source, Size Screen), byte> _aspectWarnings = new();

    /// <param name="store">Shared template cache; not disposed by the matcher.</param>
    /// <param name="logger">Receives warnings (e.g. aspect ratio mismatch); null logs nothing.</param>
    public TemplateMatcher(TemplateStore store, ILogger<TemplateMatcher>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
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
        if (template.Threshold is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(template), template.Threshold, "Threshold must be in [0, 1].");
        if (template.CoarseFactor is { } f && f is <= 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(template), f, "CoarseFactor must be in (0, 1).");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(template.CoarseCandidates, "CoarseCandidates");

        Size? source = template.SourceResolution ?? _store.GetCropMetadata(template.Path)?.SourceResolution;
        double scaleX = source is { } sx ? (double)image.Size.Width / sx.Width : 1.0;
        double scaleY = source is { } sy ? (double)image.Size.Height / sy.Height : 1.0;
        if (source is { } src)
            WarnOnAspectMismatch(template.Path, src, image.Size, scaleX, scaleY);
        // Positions follow each axis; the template size follows the scale mode.
        double uniform = Math.Min(scaleX, scaleY);
        (double sizeX, double sizeY) = template.ScaleMode == ScaleMode.Stretch ? (scaleX, scaleY) : (uniform, uniform);

        Rectangle region = GetRegion(image.Size, template.SearchRegion, scaleX, scaleY);
        if (region.Width <= 0 || region.Height <= 0)
            return [];

        Size originalSize = _store.GetSize(template.Path);
        List<MatchResult> candidates = [];
        CvArray<byte> screen = template.Grayscale ? image.Gray : image.Image;
        IReadOnlyList<double> steps = template.ScaleSteps ?? _defaultScaleSteps;
        int stepCount = steps.Count;
        foreach (double step in steps)
        {
            Size size = new(
                (int)Math.Round(originalSize.Width * sizeX * step),
                (int)Math.Round(originalSize.Height * sizeY * step));
            if (size.Width < 1 || size.Height < 1 || size.Width > region.Width || size.Height > region.Height)
                continue;

            // Derived copies this search keeps per template: a store limit below it would evict them every call.
            int variantsNeeded = stepCount * (template.CoarseFactor is null ? 1 : 2) * (template.Grayscale ? 2 : 1);
            using TemplateLease scaled = _store.Acquire(template.Path, size, template.Grayscale, variantsNeeded);
            bool wantCoarse = template.CoarseFactor is { } factor && Math.Min(size.Width, size.Height) * factor >= _minCoarseSide;
            // Null: no coarse pass for this size (too small, flat, ...): the whole region is matched.
            List<Rectangle>? coarseAreas = wantCoarse
                ? CoarseCandidates(image, template, region, size, template.CoarseFactor!.Value, variantsNeeded,
                    findAll ? Math.Min(maxResults, _maxCoarseCandidates) : template.CoarseCandidates)
                : null;
            bool coarse = coarseAreas is not null;
            int before = candidates.Count;
            foreach (Rectangle area in coarseAreas ?? [region])
                AddHits(candidates, screen, area, scaled.Image, template.Threshold, findAll && !coarse, size, originalSize);
            if (coarse && !findAll && template.CoarseFallbackToFull && candidates.Count == before)
                AddHits(candidates, screen, region, scaled.Image, template.Threshold, findAll: false, size, originalSize);
        }
        return SuppressOverlaps(candidates, maxResults);
    }

    /// <summary>Matches inside <paramref name="area"/> and adds the hits, in screen coordinates, to <paramref name="candidates"/>.</summary>
    private static void AddHits(List<MatchResult> candidates, CvArray<byte> screen, Rectangle area, CvArray<byte> template,
        double threshold, bool findAll, Size size, Size originalSize)
    {
        // A coarse area holds one candidate; the full region may hold many.
        foreach (OpenCvFindResult hit in Match(screen, area, template, threshold, findAll))
        {
            // OpenCvHelper.Point is the CENTER: top-left + size / 2 (integer division), score in [-1, 1].
            Point location = new(hit.Point.X - size.Width / 2 + area.X, hit.Point.Y - size.Height / 2 + area.Y);
            candidates.Add(new MatchResult(new Rectangle(location, size), Math.Clamp(hit.Percent, 0, 1), (double)size.Width / originalSize.Width));
        }
    }

    /// <summary>
    /// Full-size areas worth refining: peaks of a match on the downscaled screen and template,
    /// each grown by the rounding error of the coarse level. Null when a coarse pass makes no sense here
    /// (template too big for the coarse region, or flat), so the caller matches the whole region.
    /// </summary>
    private List<Rectangle>? CoarseCandidates(SearchImage image, TemplateImage template, Rectangle region, Size size, double factor,
        int variantsNeeded, int maxCandidates)
    {
        CvArray<byte> small = image.GetScaled(factor, template.Grayscale);
        Rectangle coarseRegion = Rectangle.Intersect(new Rectangle(Point.Empty, small.Size), Rectangle.FromLTRB(
            (int)Math.Floor(region.Left * factor), (int)Math.Floor(region.Top * factor),
            (int)Math.Ceiling(region.Right * factor), (int)Math.Ceiling(region.Bottom * factor)));
        Size coarseSize = new(Math.Max(1, (int)Math.Round(size.Width * factor)), Math.Max(1, (int)Math.Round(size.Height * factor)));
        if (coarseSize.Width > coarseRegion.Width || coarseSize.Height > coarseRegion.Height)
            return null;

        using TemplateLease coarseTemplate = _store.Acquire(template.Path, coarseSize, template.Grayscale, variantsNeeded);
        MCvScalar mean = default, stdDev = default;
        CvInvoke.MeanStdDev(AsMat(coarseTemplate.Image), ref mean, ref stdDev);
        if (Math.Max(stdDev.V0, Math.Max(stdDev.V1, stdDev.V2)) < _flatStdDev)
            return null;
        using Mat view = new(AsMat(small), coarseRegion);
        using Mat map = new();
        CvInvoke.MatchTemplate(view, AsMat(coarseTemplate.Image), map, TemplateMatchingType.CcoeffNormed);

        double minScore = Math.Max(0, template.Threshold - _coarseThresholdMargin);
        int pad = (int)Math.Ceiling(1 / factor) + _regionMargin;
        List<Rectangle> areas = [];
        for (int i = 0; i < maxCandidates; i++)
        {
            double minValue = 0, maxValue = 0;
            Point minLocation = default, maxLocation = default;
            CvInvoke.MinMaxLoc(map, ref minValue, ref maxValue, ref minLocation, ref maxLocation);
            if (maxValue < minScore)
                break;
            int x = (int)Math.Round((coarseRegion.X + maxLocation.X) / factor);
            int y = (int)Math.Round((coarseRegion.Y + maxLocation.Y) / factor);
            areas.Add(Rectangle.Intersect(region, new Rectangle(x - pad, y - pad, size.Width + 2 * pad, size.Height + 2 * pad)));
            // Blank the neighbourhood of this peak so the next one is another place.
            Rectangle blank = Rectangle.Intersect(new Rectangle(Point.Empty, map.Size),
                new Rectangle(maxLocation.X - coarseSize.Width / 2, maxLocation.Y - coarseSize.Height / 2, coarseSize.Width, coarseSize.Height));
            using Mat peak = new(map, blank);
            peak.SetTo(new MCvScalar(-2));
        }
        return areas;
    }

    /// <summary>Runs the library matcher on a view of <paramref name="area"/> (no copy, no ROI change on the shared image).</summary>
    private static IReadOnlyList<OpenCvFindResult> Match(CvArray<byte> screen, Rectangle area, CvArray<byte> template, double threshold, bool findAll)
    {
        if (area.Width <= 0 || area.Height <= 0 || template.Size.Width > area.Width || template.Size.Height > area.Height)
            return [];
        switch (screen)
        {
            case Image<Bgr, byte> bgr:
            {
                using Image<Bgr, byte> view = bgr.GetSubRect(area);
                return OpenCvHelper.FindTemplates(view, (Image<Bgr, byte>)template, threshold, findAll);
            }
            case Image<Gray, byte> gray:
            {
                using Image<Gray, byte> view = gray.GetSubRect(area);
                return OpenCvHelper.FindTemplates(view, (Image<Gray, byte>)template, threshold, findAll);
            }
            default:
                throw new NotSupportedException($"Unsupported image type {screen.GetType()}.");
        }
    }

    /// <summary>The image's own Mat header (shares the pixels; owned by the image, do not dispose).</summary>
    private static Mat AsMat(CvArray<byte> image) => image switch
    {
        Image<Bgr, byte> bgr => bgr.Mat,
        Image<Gray, byte> gray => gray.Mat,
        _ => throw new NotSupportedException($"Unsupported image type {image.GetType()}."),
    };

    private void WarnOnAspectMismatch(string path, Size source, Size screen, double scaleX, double scaleY)
    {
        if (Math.Abs(scaleX / scaleY - 1) <= _aspectTolerance)
            return;
        // Bounded: many distinct templates or resolutions must not grow it forever.
        if (_aspectWarnings.Count >= _maxAspectWarnings)
            _aspectWarnings.Clear();
        if (!_aspectWarnings.TryAdd((path, source, screen), 0))
            return;
        _logger.LogWarning(
            "Template '{Path}' was cropped at {SourceWidth}x{SourceHeight} but the screen is {Width}x{Height} (different aspect ratio); matching may need ScaleSteps or another ScaleMode.",
            path, source.Width, source.Height, screen.Width, screen.Height);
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
