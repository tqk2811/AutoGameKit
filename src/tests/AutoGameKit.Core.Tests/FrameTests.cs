using System.Drawing;
using AutoGameKit.Core.Models;

namespace AutoGameKit.Core.Tests;

public class FrameTests
{
    [Fact]
    public void Dispose_DisposesOwnedImage()
    {
        Bitmap bitmap = new(4, 3);
        Frame frame = new(bitmap, "Android:abc");

        Assert.Equal(new Size(4, 3), frame.Size);
        frame.Dispose();

        Assert.Throws<ObjectDisposedException>(() => frame.Image);
        // A disposed GDI+ bitmap throws ArgumentException on member access.
        Assert.Throws<ArgumentException>(() => bitmap.Width);
    }

    [Fact]
    public void DetachImage_KeepsBitmapAliveAfterDispose()
    {
        Frame frame = new(new Bitmap(2, 2), "Windows:1");

        using Bitmap detached = frame.DetachImage();
        frame.Dispose();

        Assert.Equal(2, detached.Width);
        Assert.Throws<ObjectDisposedException>(() => frame.Image);
    }

    [Fact]
    public void Clone_CopiesPixelsAndMetadataIntoIndependentBitmap()
    {
        using Bitmap bitmap = new(4, 3);
        bitmap.SetPixel(1, 2, Color.FromArgb(255, 10, 20, 30));
        DateTimeOffset at = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        using Frame frame = new(bitmap.Clone(new Rectangle(0, 0, 4, 3), bitmap.PixelFormat), "Windows:0x1", at);

        using Frame copy = frame.Clone();
        frame.Dispose();

        Assert.Equal(new Size(4, 3), copy.Size);
        Assert.Equal("Windows:0x1", copy.DeviceKey);
        Assert.Equal(at, copy.CapturedAt);
        Assert.Equal(Color.FromArgb(255, 10, 20, 30).ToArgb(), copy.Image.GetPixel(1, 2).ToArgb());
    }
}
