using System.Drawing;

namespace AutoGameKit.Vision.Ocr.Models;

/// <summary>One recognised line of text.</summary>
/// <param name="Text">Line text.</param>
/// <param name="Words">Words of the line, left to right.</param>
public sealed record OcrLine(string Text, IReadOnlyList<OcrWord> Words)
{
    /// <summary>Area covered by all words of the line.</summary>
    public Rectangle Bounds => Words.Count == 0
        ? Rectangle.Empty
        : Words.Select(x => x.Bounds).Aggregate(Rectangle.Union);
}
