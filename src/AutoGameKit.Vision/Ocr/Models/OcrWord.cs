using System.Drawing;

namespace AutoGameKit.Vision.Ocr.Models;

/// <summary>One recognised word.</summary>
/// <param name="Text">Word text.</param>
/// <param name="Bounds">Word area in the source image.</param>
public sealed record OcrWord(string Text, Rectangle Bounds);
