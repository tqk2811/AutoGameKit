namespace AutoGameKit.Vision.Ocr.Models;

/// <summary>Text read from an image.</summary>
/// <param name="Text">All lines joined with new lines.</param>
/// <param name="Lines">Recognised lines, top to bottom.</param>
public sealed record OcrResult(string Text, IReadOnlyList<OcrLine> Lines);
