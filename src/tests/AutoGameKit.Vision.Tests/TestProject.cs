using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace AutoGameKit.Vision.Tests;

/// <summary>A throw-away script project folder with <c>assets/</c> and <c>crops/</c>, plus image helpers.</summary>
internal sealed class TestProject : IDisposable
{
    public TestProject(int maxVariantsPerTemplate = TemplateStore.DefaultMaxVariantsPerTemplate)
    {
        Directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Vision.Tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, "assets"));
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, "crops"));
        Store = new TemplateStore(Directory, maxVariantsPerTemplate);
    }

    public string Directory { get; }

    public TemplateStore Store { get; }

    /// <summary>Saves a bitmap as <c>assets/&lt;relativePath&gt;</c>.</summary>
    public void SaveAsset(string relativePath, Bitmap bitmap) => Save(Path.Combine(Directory, "assets", relativePath), bitmap);

    /// <summary>Writes <c>crops/&lt;relativePath&gt;</c>.</summary>
    public void WriteCrop(string relativePath, string json)
    {
        string path = Path.Combine(Directory, "crops", relativePath);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    public void Dispose()
    {
        Store.Dispose();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp folder does not fail the test.
        }
    }

    /// <summary>Deterministic colored noise: every patch is unique, so a crop matches in one place only.</summary>
    public static Bitmap Noise(int width, int height, int seed)
    {
        Random random = new(seed);
        Bitmap bitmap = new(width, height, PixelFormat.Format24bppRgb);
        // Blocks of 4x4 pixels: survives resizing better than per-pixel noise.
        for (int y = 0; y < height; y += 4)
        {
            for (int x = 0; x < width; x += 4)
            {
                Color color = Color.FromArgb(random.Next(256), random.Next(256), random.Next(256));
                for (int dy = 0; dy < 4 && y + dy < height; dy++)
                    for (int dx = 0; dx < 4 && x + dx < width; dx++)
                        bitmap.SetPixel(x + dx, y + dy, color);
            }
        }
        return bitmap;
    }

    public static Bitmap Crop(Bitmap source, Rectangle rectangle) => source.Clone(rectangle, PixelFormat.Format24bppRgb);

    public static Bitmap Resize(Bitmap source, int width, int height)
    {
        Bitmap result = new(width, height, PixelFormat.Format24bppRgb);
        using Graphics graphics = Graphics.FromImage(result);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, width, height));
        return result;
    }

    /// <summary>Draws <paramref name="child"/> onto <paramref name="target"/> at a location.</summary>
    public static void Paste(Bitmap target, Bitmap child, Point location)
    {
        using Graphics graphics = Graphics.FromImage(target);
        graphics.DrawImageUnscaled(child, location);
    }

    private static void Save(string path, Bitmap bitmap)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bitmap.Save(path, ImageFormat.Png);
    }
}
