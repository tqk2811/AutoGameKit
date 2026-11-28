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

        OcrResult all = await engine.RecognizeAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("START GAME", all.Text);
        Assert.Contains("LEVEL 42", all.Text);

        OcrResult part = await engine.RecognizeAsync(image, new Rectangle(300, 100, 300, 100), TestContext.Current.CancellationToken);
        OcrLine line = Assert.Single(part.Lines);
        Assert.Equal("LEVEL 42", line.Text);
        // Bounds are reported in full-image coordinates, not region coordinates.
        Assert.InRange(line.Bounds.X, 300, 360);
        Assert.InRange(line.Bounds.Y, 100, 160);
    }

    [Fact]
    public async Task Recognize_EmptyRegionReturnsNothing()
    {
        Assert.SkipUnless(WindowsOcrEngine.IsAvailable(), "Windows OCR has no language pack for the user profile languages.");
        using Bitmap image = new(50, 50);
        WindowsOcrEngine engine = new();

        OcrResult result = await engine.RecognizeAsync(image, new Rectangle(100, 100, 10, 10), TestContext.Current.CancellationToken);

        Assert.Empty(result.Lines);
    }
}
