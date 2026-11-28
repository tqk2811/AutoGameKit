using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using AutoGameKit.Vision.Ocr.Interfaces;
using AutoGameKit.Vision.Ocr.Models;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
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
    /// <summary>Default for the shorter side small areas are enlarged to before reading.</summary>
    public const int DefaultMinShortSide = 300;

    private readonly Language? _language;
    private readonly int _minShortSide;

    /// <param name="languageTag">BCP-47 tag such as <c>en-US</c> or <c>vi</c>; null uses the user profile languages.</param>
    /// <param name="minShortSide">
    /// Areas whose shorter side is below this many pixels are enlarged to it (never beyond <c>MaxImageDimension</c>):
    /// Windows OCR misses small text.
    /// </param>
    /// <exception cref="NotSupportedException">No OCR language pack is installed for the language.</exception>
    public WindowsOcrEngine(string? languageTag = null, int minShortSide = DefaultMinShortSide)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minShortSide);
        _minShortSide = minShortSide;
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

    public async Task<OcrResult> RecognizeAsync(SearchImage image, Rectangle? region = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        Rectangle area = region is { } r ? Rectangle.Intersect(r, new Rectangle(Point.Empty, image.Size)) : new Rectangle(Point.Empty, image.Size);
        if (area.Width <= 0 || area.Height <= 0)
            return new OcrResult(string.Empty, []);

        Size target = GetTargetSize(area.Size, _minShortSide, (int)WinOcrEngine.MaxImageDimension);
        WinOcrEngine engine = (_language is null ? WinOcrEngine.TryCreateFromUserProfileLanguages() : WinOcrEngine.TryCreateFromLanguage(_language))
            ?? throw new NotSupportedException("Windows OCR engine could not be created.");

        using SoftwareBitmap softwareBitmap = ToSoftwareBitmap(image, area, target);
        WinOcrResult result = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);

        // Real factors after rounding, per axis.
        double scaleX = (double)target.Width / area.Width;
        double scaleY = (double)target.Height / area.Height;
        List<OcrLine> lines = result.Lines
            .Select(line => new OcrLine(
                line.Text,
                line.Words.Select(word => new OcrWord(word.Text, MapBack(word.BoundingRect, area, scaleX, scaleY))).ToList()))
            .ToList();
        return new OcrResult(string.Join(Environment.NewLine, lines.Select(x => x.Text)), lines);
    }

    /// <summary>
    /// Size the area is resampled to: small areas are enlarged so the shorter side reaches <paramref name="minShortSide"/>
    /// (Windows OCR reads small text poorly), and nothing exceeds <paramref name="maxDimension"/> (Windows OCR refuses it).
    /// The aspect ratio is kept; the result is rounded to whole pixels.
    /// </summary>
    internal static Size GetTargetSize(Size area, int minShortSide, int maxDimension)
    {
        double scale = Math.Max(1.0, (double)minShortSide / Math.Min(area.Width, area.Height));
        scale = Math.Min(scale, (double)maxDimension / Math.Max(area.Width, area.Height));
        return new Size(
            Math.Clamp((int)Math.Round(area.Width * scale), 1, maxDimension),
            Math.Clamp((int)Math.Round(area.Height * scale), 1, maxDimension));
    }

    internal static Rectangle MapBack(Windows.Foundation.Rect rect, Rectangle area, double scaleX, double scaleY)
        => Rectangle.FromLTRB(
            area.X + (int)Math.Floor(rect.Left / scaleX),
            area.Y + (int)Math.Floor(rect.Top / scaleY),
            area.X + (int)Math.Ceiling(rect.Right / scaleX),
            area.Y + (int)Math.Ceiling(rect.Bottom / scaleY));

    /// <summary>Resamples the area of the shared (read-only) OpenCV image into a new BGRA SoftwareBitmap.</summary>
    private static SoftwareBitmap ToSoftwareBitmap(SearchImage image, Rectangle area, Size target)
    {
        using Image<Bgr, byte> view = image.Image.GetSubRect(area);
        using Mat resized = new();
        Inter interpolation = target.Width >= area.Width ? Inter.Cubic : Inter.Area;
        CvInvoke.Resize(view, resized, target, interpolation: interpolation);
        using Mat bgra = new();
        CvInvoke.CvtColor(resized, bgra, ColorConversion.Bgr2Bgra);

        byte[] pixels = new byte[target.Width * target.Height * 4];
        // A Mat freshly allocated by CvtColor is continuous: rows are packed without padding.
        Marshal.Copy(bgra.DataPointer, pixels, 0, pixels.Length);
        return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, target.Width, target.Height, BitmapAlphaMode.Premultiplied);
    }
}
