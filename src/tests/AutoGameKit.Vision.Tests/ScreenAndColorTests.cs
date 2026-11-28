using System.Drawing;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Vision.Tests;

public sealed class ScreenAndColorTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    [Fact]
    public void Recognize_PicksScreenWhoseMarkersAllMatch()
    {
        using Bitmap menu = TestProject.Noise(160, 120, seed: 20);
        using Bitmap battle = TestProject.Noise(160, 120, seed: 21);
        using (Bitmap a = TestProject.Crop(menu, new Rectangle(10, 10, 30, 30)))
            _project.SaveAsset("menu/a.png", a);
        using (Bitmap b = TestProject.Crop(menu, new Rectangle(100, 70, 30, 30)))
            _project.SaveAsset("menu/b.png", b);
        using (Bitmap c = TestProject.Crop(battle, new Rectangle(50, 50, 30, 30)))
            _project.SaveAsset("battle/c.png", c);
        // A full screenshot used as marker, compared against the whole (rescaled) screen.
        _project.SaveAsset("battle/full.png", battle);
        ScreenDefinition[] screens =
        [
            new() { Name = "menu", Markers = [new() { Path = "menu/a.png" }, new() { Path = "menu/b.png" }] },
            new() { Name = "battle", Markers = [new() { Path = "battle/full.png", SourceResolution = new Size(160, 120), Threshold = 0.8 }] },
            new() { Name = "half", Markers = [new() { Path = "menu/a.png" }, new() { Path = "battle/c.png" }] },
        ];
        ScreenRecognizer recognizer = new(new TemplateMatcher(_project.Store));

        using (SearchImage image = new(menu))
            Assert.Equal("menu", recognizer.Recognize(image, screens)?.Screen.Name);

        using Bitmap bigBattle = TestProject.Resize(battle, 320, 240);
        using (SearchImage image = new(bigBattle))
            Assert.Equal("battle", recognizer.Recognize(image, screens)?.Screen.Name);

        using Bitmap unknown = TestProject.Noise(160, 120, seed: 22);
        using (SearchImage image = new(unknown))
            Assert.Null(recognizer.Recognize(image, screens));
    }

    [Fact]
    public void PixelColor_ReadsAndComparesWithScaling()
    {
        using Bitmap screen = new(200, 100);
        using (Graphics graphics = Graphics.FromImage(screen))
        {
            graphics.Clear(Color.Black);
            graphics.FillRectangle(Brushes.Red, 100, 50, 20, 20);
        }
        using SearchImage image = new(screen);
        PixelColorMatcher matcher = new();

        Assert.Equal(Color.FromArgb(255, 0, 0).ToArgb(), matcher.GetColor(image, new Point(105, 55)).ToArgb());
        Assert.True(matcher.IsMatch(image, new Point(105, 55), Color.FromArgb(250, 5, 5), tolerance: 10));
        Assert.False(matcher.IsMatch(image, new Point(105, 55), Color.FromArgb(200, 0, 0), tolerance: 10));
        // (52, 27) on a 100x50 capture is (104, 54) on this 200x100 screen.
        Assert.True(matcher.IsMatch(image, new Point(52, 27), Color.Red, sourceResolution: new Size(100, 50)));
        Assert.Throws<ArgumentOutOfRangeException>(() => matcher.GetColor(image, new Point(200, 0)));
    }
}
