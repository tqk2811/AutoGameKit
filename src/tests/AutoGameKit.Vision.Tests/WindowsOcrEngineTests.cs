using System.Drawing;
using System.Drawing.Text;
using AutoGameKit.Vision.Ocr;
using AutoGameKit.Vision.Ocr.Models;

namespace AutoGameKit.Vision.Tests;

public sealed class WindowsOcrEngineTests
{
    private const string _language = "en-US";

    [Fact]
    public async Task Recognize_ReadsRenderedTextInRegion()
    {
        Assert.SkipUnless(WindowsOcrEngine.IsAvailable(_language), $"Windows OCR language pack '{_language}' is not installed.");
        using Bitmap image = new(600, 200);
        using (Graphics graphics = Graphics.FromImage(image))
        using (Font font = new("Arial", 36, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            graphics.Clear(Color.White);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString("START GAME", font, Brushes.Black, 20, 20);
            graphics.DrawString("LEVEL 42", font, Brushes.Black, 320, 120);
        }
        WindowsOcrEngine engine = new(_language);
        using SearchImage search = new(image);

        OcrResult all = await engine.RecognizeAsync(search, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("START GAME", all.Text);
        Assert.Contains("LEVEL 42", all.Text);

        OcrResult part = await engine.RecognizeAsync(search, new Rectangle(300, 100, 300, 100), TestContext.Current.CancellationToken);
        OcrLine line = Assert.Single(part.Lines);
        Assert.Equal("LEVEL 42", line.Text);
        // Bounds are reported in full-image coordinates, not region coordinates.
        Assert.InRange(line.Bounds.X, 300, 360);
        Assert.InRange(line.Bounds.Y, 100, 160);
    }

    [Theory]
    [InlineData(100, 20, 1500, 300)] // small: shorter side enlarged to 300
    [InlineData(800, 600, 800, 600)] // large enough: unchanged
    [InlineData(20000, 100, 10000, 50)] // too long: shrunk to the maximum
    [InlineData(5000, 10, 10000, 20)] // enlarging stops at the maximum
    [InlineData(7, 3, 700, 300)]
    public void GetTargetSize_EnlargesSmallAreasWithinMaximum(int width, int height, int expectedWidth, int expectedHeight)
        => Assert.Equal(new Size(expectedWidth, expectedHeight), WindowsOcrEngine.GetTargetSize(new Size(width, height), 300, 10000));

    [Fact]
    public void MapBack_UsesPerAxisFactorsAfterRounding()
    {
        // A 7x3 area at (100, 50) resampled to 700x300: factors 100 and 100.
        Rectangle area = new(100, 50, 7, 3);
        Size target = WindowsOcrEngine.GetTargetSize(area.Size, 300, 10000);
        Rectangle mapped = WindowsOcrEngine.MapBack(new Windows.Foundation.Rect(100, 100, 400, 100), area,
            (double)target.Width / area.Width, (double)target.Height / area.Height);
        Assert.Equal(Rectangle.FromLTRB(101, 51, 105, 52), mapped);
    }

    [Fact]
    public async Task Recognize_ReadsSmallTextInSmallRegion()
    {
        Assert.SkipUnless(WindowsOcrEngine.IsAvailable(_language), $"Windows OCR language pack '{_language}' is not installed.");
        using Bitmap bitmap = new(400, 200);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (Font font = new("Arial", 10, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            graphics.Clear(Color.White);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString("LEVEL 42", font, Brushes.Black, 205, 103);
        }
        using SearchImage image = new(bitmap);

        OcrResult result = await new WindowsOcrEngine(_language).RecognizeAsync(image, new Rectangle(200, 100, 60, 16), TestContext.Current.CancellationToken);

        OcrLine line = Assert.Single(result.Lines);
        Assert.Equal("LEVEL 42", line.Text);
        Assert.InRange(line.Bounds.X, 200, 212);
        Assert.InRange(line.Bounds.Y, 100, 110);
    }

    [Fact]
    public async Task Recognize_EmptyRegionReturnsNothing()
    {
        Assert.SkipUnless(WindowsOcrEngine.IsAvailable(), "Windows OCR has no language pack for the user profile languages.");
        using Bitmap bitmap = new(50, 50);
        using SearchImage image = new(bitmap);
        WindowsOcrEngine engine = new();

        OcrResult result = await engine.RecognizeAsync(image, new Rectangle(100, 100, 10, 10), TestContext.Current.CancellationToken);

        Assert.Empty(result.Lines);
    }
}
