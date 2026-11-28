using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using AutoGameKit.Vision.Ocr.Interfaces;
using AutoGameKit.Vision.Ocr.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using WinOcrEngine = Windows.Media.Ocr.OcrEngine;
using WinOcrResult = Windows.Media.Ocr.OcrResult;

namespace AutoGameKit.Vision.Ocr;

/// <summary>
/// <see cref="IOcrEngine"/> on the built-in Windows OCR (<c>Windows.Media.Ocr</c>): offline, no model to ship,
/// but each language needs its Windows OCR language pack (Settings &gt; Time &amp; language &gt; Language).
/// <para>Thread-safe: every call uses its own WinRT engine instance.</para>
/// </summary>
public sealed class WindowsOcrEngine : IOcrEngine
{
    private readonly Language? _language;

    /// <param name="languageTag">BCP-47 tag such as <c>en-US</c> or <c>vi</c>; null uses the user profile languages.</param>
    /// <exception cref="NotSupportedException">No OCR language pack is installed for the language.</exception>
    public WindowsOcrEngine(string? languageTag = null)
    {
        if (languageTag is not null)
        {
            _language = new Language(languageTag);
            if (!WinOcrEngine.IsLanguageSupported(_language))
                throw new NotSupportedException($"Windows OCR has no language pack for '{languageTag}'.");
        }
        else if (WinOcrEngine.TryCreateFromUserProfileLanguages() is null)
        {
            throw new NotSupportedException("Windows OCR supports none of the user profile languages.");
        }
    }

    /// <summary>True when Windows OCR can read <paramref name="languageTag"/> (null: any user profile language).</summary>
    public static bool IsAvailable(string? languageTag = null)
        => languageTag is null
            ? WinOcrEngine.TryCreateFromUserProfileLanguages() is not null
            : WinOcrEngine.IsLanguageSupported(new Language(languageTag));

    public async Task<OcrResult> RecognizeAsync(Bitmap image, Rectangle? region = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        Rectangle area = region is { } r ? Rectangle.Intersect(r, new Rectangle(Point.Empty, image.Size)) : new Rectangle(Point.Empty, image.Size);
        if (area.Width <= 0 || area.Height <= 0)
            return new OcrResult(string.Empty, []);

        // Windows OCR refuses images larger than MaxImageDimension: shrink, then map the bounds back.
        double scale = Math.Min(1.0, (double)WinOcrEngine.MaxImageDimension / Math.Max(area.Width, area.Height));
        WinOcrEngine engine = (_language is null ? WinOcrEngine.TryCreateFromUserProfileLanguages() : WinOcrEngine.TryCreateFromLanguage(_language))
            ?? throw new NotSupportedException("Windows OCR engine could not be created.");

        using SoftwareBitmap softwareBitmap = ToSoftwareBitmap(image, area, scale);
        WinOcrResult result = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);

        List<OcrLine> lines = result.Lines
            .Select(line => new OcrLine(
                line.Text,
                line.Words.Select(word => new OcrWord(word.Text, MapBack(word.BoundingRect, area, scale))).ToList()))
            .ToList();
        return new OcrResult(string.Join(Environment.NewLine, lines.Select(x => x.Text)), lines);
    }

    private static Rectangle MapBack(Windows.Foundation.Rect rect, Rectangle area, double scale)
        => Rectangle.FromLTRB(
            area.X + (int)Math.Floor(rect.Left / scale),
            area.Y + (int)Math.Floor(rect.Top / scale),
            area.X + (int)Math.Ceiling(rect.Right / scale),
            area.Y + (int)Math.Ceiling(rect.Bottom / scale));

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap image, Rectangle area, double scale)
    {
        int width = Math.Max(1, (int)(area.Width * scale));
        int height = Math.Max(1, (int)(area.Height * scale));
        using Bitmap bgra = new(width, height, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(bgra))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(image, new Rectangle(0, 0, width, height), area, GraphicsUnit.Pixel);
        }

        BitmapData data = bgra.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * width * 4, width * 4);
            // GDI+ 32bppArgb is laid out B, G, R, A in memory: the same as Bgra8.
            return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bgra.UnlockBits(data);
        }
    }
}
