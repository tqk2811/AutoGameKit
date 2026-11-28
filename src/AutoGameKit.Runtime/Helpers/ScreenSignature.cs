using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace AutoGameKit.Runtime.Helpers;

/// <summary>
/// 64-bit average hash of a screen (8x8 grayscale, one bit per cell above the mean): equal for the
/// same screen with small noise, different once the screen changes. Used to tell "stuck on the same
/// screen" from "the loop is making progress"; not for recognition.
/// </summary>
public static class ScreenSignature
{
    private const int Side = 8;

    /// <summary>Hash of <paramref name="image"/>. Call from the thread that owns the bitmap (GDI+ is not thread-safe).</summary>
    public static ulong Compute(Bitmap image)
    {
        ArgumentNullException.ThrowIfNull(image);
        using Bitmap small = new(Side, Side, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(small))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.DrawImage(image, new Rectangle(0, 0, Side, Side));
        }
        Span<int> gray = stackalloc int[Side * Side];
        long sum = 0;
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                Color c = small.GetPixel(x, y);
                int value = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                gray[y * Side + x] = value;
                sum += value;
            }
        }
        int mean = (int)(sum / gray.Length);
        ulong hash = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            if (gray[i] > mean)
                hash |= 1UL << i;
        }
        return hash;
    }
}
