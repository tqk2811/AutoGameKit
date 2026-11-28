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
}
