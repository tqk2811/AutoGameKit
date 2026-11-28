using System.Drawing;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Ocr.Interfaces;
using AutoGameKit.Vision.Ocr.Models;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>OCR returning a fixed text.</summary>
public sealed class FakeOcr(string text) : IOcrEngine
{
    public Rectangle? LastRegion { get; private set; }

    public Task<OcrResult> RecognizeAsync(SearchImage image, Rectangle? region = null, CancellationToken cancellationToken = default)
    {
        LastRegion = region;
        return Task.FromResult(new OcrResult(text, []));
    }
}
