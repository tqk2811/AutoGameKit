using System.Drawing;
using AutoGameKit.Vision.Ocr.Models;

namespace AutoGameKit.Vision.Ocr.Interfaces;

/// <summary>
/// Text recognition behind the "Read text" command, kept behind an interface so the engine
/// (Windows OCR, Tesseract, a cloud service...) can be swapped. Implementations must be thread-safe.
/// </summary>
public interface IOcrEngine
{
    /// <summary>Reads the text of an image.</summary>
    /// <param name="image">Screen image; only read (safe to share with other threads), not kept.</param>
    /// <param name="region">Area to read, in image coordinates; null reads the whole image.</param>
    /// <returns>Recognised text; bounds are in <paramref name="image"/> coordinates.</returns>
    Task<OcrResult> RecognizeAsync(SearchImage image, Rectangle? region = null, CancellationToken cancellationToken = default);
}
