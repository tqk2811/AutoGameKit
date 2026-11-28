using System.Drawing;
using AutoGameKit.Core.Models;
using Emgu.CV;
using Emgu.CV.Structure;

namespace AutoGameKit.Vision;

/// <summary>
/// A screen image converted once to the OpenCV format, so several searches on the same frame
/// (find image, compare color, recognise screen) do not convert the bitmap again.
/// <para>Read-only after construction: one instance can be searched from several threads.</para>
/// </summary>
public sealed class SearchImage : IDisposable
{
    private readonly Image<Bgr, byte> _image;

    /// <summary>Converts a bitmap; the bitmap is not kept and stays owned by the caller.</summary>
    public SearchImage(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        _image = bitmap.ToImage<Bgr, byte>();
        Size = _image.Size;
    }

    /// <summary>Converts the image of a frame; the frame keeps ownership of its bitmap.</summary>
    public SearchImage(Frame frame) : this((frame ?? throw new ArgumentNullException(nameof(frame))).Image)
    {
    }

    /// <summary>Image size in device pixels.</summary>
    public Size Size { get; }

    internal Image<Bgr, byte> Image => _image;

    public void Dispose() => _image.Dispose();
}
