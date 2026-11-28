using System.Drawing;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision.Tests;

public sealed class TemplateMatcherTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TemplateMatcher _matcher;

    public TemplateMatcherTests()
    {
        _matcher = new TemplateMatcher(_project.Store);
    }

    public void Dispose() => _project.Dispose();

    [Fact]
    public void Find_ReturnsLocationOfCroppedTemplate()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 1);
        Rectangle crop = new(100, 60, 40, 32);
        using (Bitmap template = TestProject.Crop(screen, crop))
            _project.SaveAsset("ui/ok.png", template);
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage { Path = "ui/ok.png" });

        Assert.NotNull(result);
        Assert.Equal(crop, result.Bounds);
        Assert.Equal(new Point(120, 76), result.Center);
        Assert.True(result.Score > 0.99, $"score {result.Score}");
        Assert.InRange(result.Score, 0, 1);
    }

    [Fact]
    public void Find_ReturnsNullWhenTemplateIsAbsent()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 1);
        using (Bitmap other = TestProject.Noise(40, 32, seed: 2))
            _project.SaveAsset("missing.png", other);
        using SearchImage image = new(screen);

        Assert.Null(_matcher.Find(image, new TemplateImage { Path = "missing.png", Threshold = 0.9 }));
    }

    [Fact]
    public void Find_OnlySearchesInsideRegion()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 3);
        Rectangle crop = new(200, 150, 30, 30);
        using (Bitmap template = TestProject.Crop(screen, crop))
            _project.SaveAsset("t.png", template);
        using SearchImage image = new(screen);

        Assert.Null(_matcher.Find(image, new TemplateImage { Path = "t.png", SearchRegion = new Rectangle(0, 0, 160, 120) }));
        MatchResult? inside = _matcher.Find(image, new TemplateImage { Path = "t.png", SearchRegion = new Rectangle(180, 130, 80, 80) });
        Assert.NotNull(inside);
        Assert.Equal(crop, inside.Bounds);
    }

    [Fact]
    public void FindAll_ReturnsEveryCopyBestFirst()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 4);
        using Bitmap icon = TestProject.Noise(24, 24, seed: 5);
        Point[] places = [new(10, 10), new(150, 40), new(260, 190)];
        foreach (Point place in places)
            TestProject.Paste(screen, icon, place);
        _project.SaveAsset("icon.png", icon);
        using SearchImage image = new(screen);

        IReadOnlyList<MatchResult> results = _matcher.FindAll(image, new TemplateImage { Path = "icon.png" });

        Assert.Equal(places.OrderBy(p => p.X), results.Select(r => r.Bounds.Location).OrderBy(p => p.X));
        Assert.Equal(results.OrderByDescending(r => r.Score), results);
        Assert.All(results, r => Assert.InRange(r.Score, 0, 1));
        Assert.Single(_matcher.FindAll(image, new TemplateImage { Path = "icon.png" }, maxResults: 1));
    }

    [Fact]
    public void Find_RescalesTemplateFromSourceResolution()
    {
        // Template cropped on a 320x240 screen, game now running at 480x360.
        using Bitmap original = TestProject.Noise(320, 240, seed: 6);
        Rectangle crop = new(80, 40, 64, 48);
        using (Bitmap template = TestProject.Crop(original, crop))
            _project.SaveAsset("scaled.png", template);
        using Bitmap screen = TestProject.Resize(original, 480, 360);
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage
        {
            Path = "scaled.png",
            SourceResolution = new Size(320, 240),
            SearchRegion = new Rectangle(60, 20, 120, 100),
            Threshold = 0.8,
        });

        Assert.NotNull(result);
        Assert.Equal(new Size(96, 72), result.Bounds.Size);
        Assert.InRange(result.Bounds.X, 119, 121);
        Assert.InRange(result.Bounds.Y, 59, 61);
        Assert.Equal(1.5, result.Scale, 3);
    }

    [Fact]
    public void Find_ReadsSourceResolutionFromCropMetadata()
    {
        using Bitmap original = TestProject.Noise(320, 240, seed: 7);
        using (Bitmap template = TestProject.Crop(original, new Rectangle(160, 120, 64, 48)))
            _project.SaveAsset("a/b.png", template);
        _project.WriteCrop("a/b.png.json", """{"sourceImage":"a/full.png","x":160,"y":120,"width":64,"height":48,"sourceWidth":320,"sourceHeight":240}""");
        using Bitmap screen = TestProject.Resize(original, 640, 480);
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage { Path = "a/b.png", Threshold = 0.8 });

        Assert.NotNull(result);
        Assert.Equal(new Size(128, 96), result.Bounds.Size);
        Assert.InRange(result.Bounds.X, 319, 321);
    }

    [Fact]
    public void Find_ScaleStepsTolerateInexactScaling()
    {
        // The UI is 20% larger than the resolution change alone predicts.
        using Bitmap icon = TestProject.Noise(40, 40, seed: 8);
        using Bitmap screen = TestProject.Noise(320, 240, seed: 9);
        using (Bitmap bigger = TestProject.Resize(icon, 48, 48))
            TestProject.Paste(screen, bigger, new Point(100, 100));
        _project.SaveAsset("icon.png", icon);
        using SearchImage image = new(screen);

        Assert.Null(_matcher.Find(image, new TemplateImage { Path = "icon.png", Threshold = 0.8 }));
        MatchResult? result = _matcher.Find(image, new TemplateImage { Path = "icon.png", Threshold = 0.8, ScaleSteps = [0.9, 1.0, 1.1, 1.2] });

        Assert.NotNull(result);
        Assert.Equal(new Rectangle(100, 100, 48, 48), result.Bounds);
    }

    [Fact]
    public void Find_IsSafeFromManyThreads()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 10);
        Rectangle crop = new(50, 50, 32, 32);
        using (Bitmap template = TestProject.Crop(screen, crop))
            _project.SaveAsset("p.png", template);
        using SearchImage image = new(screen);
        TemplateImage[] templates =
        [
            new() { Path = "p.png" },
            new() { Path = "p.png", SearchRegion = new Rectangle(40, 40, 60, 60) },
            new() { Path = "p.png", ScaleSteps = [0.95, 1.0] },
        ];

        Rectangle[] found = new Rectangle[64];
        Parallel.For(0, found.Length, i => found[i] = _matcher.Find(image, templates[i % templates.Length])?.Bounds ?? Rectangle.Empty);

        Assert.All(found, bounds => Assert.Equal(crop, bounds));
    }

    [Fact]
    public void Store_RejectsPathOutsideAssets()
    {
        using Bitmap screen = TestProject.Noise(32, 32, seed: 11);
        using SearchImage image = new(screen);

        Assert.Throws<ArgumentException>(() => _matcher.Find(image, new TemplateImage { Path = "../secret.png" }));
    }

    [Fact]
    public void Store_InvalidateReloadsEditedTemplate()
    {
        using Bitmap screen = TestProject.Noise(200, 200, seed: 12);
        Rectangle first = new(10, 10, 30, 30);
        Rectangle second = new(120, 120, 30, 30);
        using (Bitmap template = TestProject.Crop(screen, first))
            _project.SaveAsset("e.png", template);
        using SearchImage image = new(screen);
        TemplateImage template2 = new() { Path = "e.png" };
        Assert.Equal(first, _matcher.Find(image, template2)?.Bounds);

        using (Bitmap edited = TestProject.Crop(screen, second))
            _project.SaveAsset("e.png", edited);
        Assert.Equal(first, _matcher.Find(image, template2)?.Bounds);

        _project.Store.Invalidate("e.png");
        Assert.Equal(second, _matcher.Find(image, template2)?.Bounds);
    }
}
