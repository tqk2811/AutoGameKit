using System.Drawing;
using AutoGameKit.Vision.Enums;
using AutoGameKit.Vision.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Vision.Tests;

/// <summary>Scale modes, aspect ratio changes, grayscale and coarse-to-fine search.</summary>
public sealed class TemplateMatcherScaleTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly ListLogger _logger = new();
    private readonly TemplateMatcher _matcher;

    public TemplateMatcherScaleTests()
    {
        _matcher = new TemplateMatcher(_project.Store, _logger);
    }

    public void Dispose() => _project.Dispose();

    [Fact]
    public void Uniform_KeepsTemplateShapeOnWiderScreenAndWarns()
    {
        // Cropped on 320x240 (4:3); the game now runs at 480x240 and keeps its UI unscaled (min(1.5, 1) = 1).
        using Bitmap icon = TestProject.Noise(40, 40, seed: 50);
        _project.SaveAsset("wide.png", icon);
        using Bitmap screen = TestProject.Noise(480, 240, seed: 51);
        TestProject.Paste(screen, icon, new Point(300, 100));
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage
        {
            Path = "wide.png",
            SourceResolution = new Size(320, 240),
            // (200, 100) on the 4:3 capture is x * 1.5 = 300 on the wide screen.
            SearchRegion = new Rectangle(190, 90, 60, 60),
        });

        Assert.NotNull(result);
        Assert.Equal(new Rectangle(300, 100, 40, 40), result.Bounds);
        Assert.Equal(1.0, result.Scale, 3);
        string warning = Assert.Single(_logger.Messages);
        Assert.Contains("aspect ratio", warning);
    }

    [Fact]
    public void Stretch_ScalesEachAxis()
    {
        using Bitmap original = TestProject.Noise(320, 240, seed: 52);
        using (Bitmap template = TestProject.Crop(original, new Rectangle(80, 40, 64, 48)))
            _project.SaveAsset("stretch.png", template);
        using Bitmap screen = TestProject.Resize(original, 640, 240);
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage
        {
            Path = "stretch.png",
            SourceResolution = new Size(320, 240),
            ScaleMode = ScaleMode.Stretch,
            Threshold = 0.8,
        });

        Assert.NotNull(result);
        Assert.Equal(new Size(128, 48), result.Bounds.Size);
        Assert.InRange(result.Bounds.X, 159, 161);
        Assert.InRange(result.Bounds.Y, 39, 41);
    }

    [Fact]
    public void SameAspectRatio_DoesNotWarn()
    {
        using Bitmap original = TestProject.Noise(320, 240, seed: 53);
        using (Bitmap template = TestProject.Crop(original, new Rectangle(80, 40, 64, 48)))
            _project.SaveAsset("same.png", template);
        using Bitmap screen = TestProject.Resize(original, 640, 480);
        using SearchImage image = new(screen);

        Assert.NotNull(_matcher.Find(image, new TemplateImage { Path = "same.png", SourceResolution = new Size(320, 240), Threshold = 0.8 }));
        Assert.Empty(_logger.Messages);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, 0.5)]
    [InlineData(true, 0.25)]
    public void Find_OnFullHdScreen_ReturnsExactLocation(bool grayscale, double? coarseFactor)
    {
        using Bitmap screen = TestProject.Noise(1920, 1080, seed: 54);
        Rectangle crop = new(1337, 777, 96, 64);
        using (Bitmap template = TestProject.Crop(screen, crop))
            _project.SaveAsset("hd.png", template);
        using SearchImage image = new(screen);

        MatchResult? result = _matcher.Find(image, new TemplateImage { Path = "hd.png", Grayscale = grayscale, CoarseFactor = coarseFactor });

        Assert.NotNull(result);
        Assert.Equal(crop, result.Bounds);
        Assert.InRange(result.Score, 0.99, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindAll_CoarseToFine_FindsEveryCopy(bool grayscale)
    {
        using Bitmap screen = TestProject.Noise(1280, 720, seed: 55);
        using Bitmap icon = TestProject.Noise(48, 48, seed: 56);
        Point[] places = [new(10, 10), new(600, 300), new(1200, 650), new(333, 444)];
        foreach (Point place in places)
            TestProject.Paste(screen, icon, place);
        _project.SaveAsset("many.png", icon);
        using SearchImage image = new(screen);

        IReadOnlyList<MatchResult> results = _matcher.FindAll(image, new TemplateImage { Path = "many.png", Grayscale = grayscale, CoarseFactor = 0.5 });

        Assert.Equal(places.OrderBy(p => p.X), results.Select(r => r.Bounds.Location).OrderBy(p => p.X));
    }

    [Fact]
    public void Find_Coarse_FallsBackToFullSizeWhenLookAlikesHideTheMatch()
    {
        // The template is a 64x64 frame with a small icon in it. Six look-alikes share the frame but carry other
        // icons, and sit on the coarse grid, so at the coarse level they outscore the real one (off the grid).
        using Bitmap frame = TestProject.Noise(64, 64, seed: 60);
        using Bitmap icon = TestProject.Noise(16, 16, seed: 61);
        using Bitmap template = (Bitmap)frame.Clone();
        TestProject.Paste(template, icon, new Point(24, 24));
        _project.SaveAsset("frame.png", template);

        using Bitmap screen = TestProject.Noise(640, 360, seed: 62);
        for (int i = 0; i < 6; i++)
        {
            using Bitmap decoy = (Bitmap)frame.Clone();
            using Bitmap otherIcon = TestProject.Noise(16, 16, seed: 70 + i);
            TestProject.Paste(decoy, otherIcon, new Point(24, 24));
            TestProject.Paste(screen, decoy, new Point(8 + (i % 3) * 200, 8 + (i / 3) * 160));
        }
        Point real = new(417, 261);
        TestProject.Paste(screen, template, real);
        using SearchImage image = new(screen);

        MatchResult? withFallback = _matcher.Find(image, new TemplateImage { Path = "frame.png", CoarseFactor = 0.25, Threshold = 0.95 });
        MatchResult? withoutFallback = _matcher.Find(image, new TemplateImage { Path = "frame.png", CoarseFactor = 0.25, Threshold = 0.95, CoarseFallbackToFull = false });
        MatchResult? moreCandidates = _matcher.Find(image, new TemplateImage { Path = "frame.png", CoarseFactor = 0.25, Threshold = 0.95, CoarseCandidates = 12, CoarseFallbackToFull = false });

        Assert.Equal(new Rectangle(real, new Size(64, 64)), withFallback?.Bounds);
        Assert.Null(withoutFallback);
        Assert.Equal(new Rectangle(real, new Size(64, 64)), moreCandidates?.Bounds);
    }

    [Fact]
    public void Find_RejectsOutOfRangeOptions()
    {
        using Bitmap screen = TestProject.Noise(64, 64, seed: 57);
        using (Bitmap template = TestProject.Crop(screen, new Rectangle(0, 0, 16, 16)))
            _project.SaveAsset("o.png", template);
        using SearchImage image = new(screen);

        Assert.Throws<ArgumentOutOfRangeException>(() => _matcher.Find(image, new TemplateImage { Path = "o.png", Threshold = 1.5 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _matcher.Find(image, new TemplateImage { Path = "o.png", CoarseFactor = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => _matcher.Find(image, new TemplateImage { Path = "o.png", CoarseCandidates = 0 }));
    }

    private sealed class ListLogger : ILogger<TemplateMatcher>
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_messages)
                    return [.. _messages];
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_messages)
                _messages.Add(formatter(state, exception));
        }
    }
}
