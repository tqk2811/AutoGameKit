using System.Drawing;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision.Tests;

public sealed class TemplateStoreTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TemplateMatcher _matcher;

    public TemplateStoreTests()
    {
        _matcher = new TemplateMatcher(_project.Store);
    }

    public void Dispose() => _project.Dispose();

    [Fact]
    public void Invalidate_WhileManyThreadsSearch_DoesNotBreakSearches()
    {
        using Bitmap screen = TestProject.Noise(320, 240, seed: 40);
        Rectangle crop = new(60, 40, 40, 40);
        using (Bitmap template = TestProject.Crop(screen, crop))
            _project.SaveAsset("busy.png", template);
        using SearchImage image = new(screen);
        TemplateImage[] templates =
        [
            new() { Path = "busy.png" },
            new() { Path = "busy.png", ScaleSteps = [0.97, 1.0] },
            new() { Path = "busy.png", Grayscale = true },
        ];

        using CancellationTokenSource stop = new();
        Task invalidator = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                _project.Store.Invalidate("busy.png");
        });
        Rectangle[] found = new Rectangle[400];
        try
        {
            Parallel.For(0, found.Length, i => found[i] = _matcher.Find(image, templates[i % templates.Length])?.Bounds ?? Rectangle.Empty);
        }
        finally
        {
            stop.Cancel();
            invalidator.Wait(TestContext.Current.CancellationToken);
        }

        Assert.All(found, bounds => Assert.Equal(crop, bounds));
    }

    [Fact]
    public void Lease_KeepsImageAliveAfterInvalidateAndDispose()
    {
        using (Bitmap template = TestProject.Noise(16, 16, seed: 41))
            _project.SaveAsset("held.png", template);

        using TemplateLease lease = _project.Store.Acquire("held.png", new Size(16, 16), gray: false);
        _project.Store.Invalidate("held.png");
        _project.Store.Dispose();

        // Still readable: disposed only when the lease ends.
        Assert.Equal(16 * 16 * 3, lease.Image.Bytes.Length);
    }

    [Fact]
    public void FailedLoad_IsRetriedOnNextCall()
    {
        using Bitmap screen = TestProject.Noise(120, 120, seed: 42);
        using SearchImage image = new(screen);
        TemplateImage template = new() { Path = "later.png" };

        Assert.Throws<FileNotFoundException>(() => _matcher.Find(image, template));

        using (Bitmap created = TestProject.Crop(screen, new Rectangle(20, 20, 30, 30)))
            _project.SaveAsset("later.png", created);
        Assert.Equal(new Rectangle(20, 20, 30, 30), _matcher.Find(image, template)?.Bounds);
    }

    [Fact]
    public void MissingCropMetadata_IsNotCached()
    {
        Assert.Null(_project.Store.GetCropMetadata("late.png"));

        _project.WriteCrop("late.png.json", """{"x":1,"y":2,"width":3,"height":4,"sourceWidth":640,"sourceHeight":480}""");

        Assert.Equal(new Size(640, 480), _project.Store.GetCropMetadata("late.png")?.SourceResolution);
    }

    [Fact]
    public void ResizedCopies_AreBoundedPerTemplate()
    {
        using TestProject project = new(maxVariantsPerTemplate: 2);
        using Bitmap screen = TestProject.Noise(200, 200, seed: 43);
        using (Bitmap template = TestProject.Crop(screen, new Rectangle(50, 50, 40, 40)))
            project.SaveAsset("many.png", template);
        using SearchImage image = new(screen);
        TemplateMatcher matcher = new(project.Store);

        MatchResult? result = matcher.Find(image, new TemplateImage { Path = "many.png", ScaleSteps = [0.8, 0.85, 0.9, 0.95, 1.0, 1.05] });

        Assert.Equal(new Rectangle(50, 50, 40, 40), result?.Bounds);
        Assert.Equal(2, project.Store.GetVariantCount("many.png"));
    }
}
