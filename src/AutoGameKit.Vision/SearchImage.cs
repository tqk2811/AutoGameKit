using System.Collections.Concurrent;
using System.Drawing;
using AutoGameKit.Core.Models;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;

namespace AutoGameKit.Vision;

/// <summary>
/// A screen image converted once to the OpenCV format: the single input type of every Vision API
/// (template matching, screen recognition, pixel color, OCR, embeddings), so several operations on the
/// same frame do not convert or read the GDI+ bitmap again.
/// <para>
/// The pixels are NEVER written after construction: every consumer only reads them (or a view on them),
/// so one instance can be used from several threads at once. Derived copies (grayscale, downscaled) are
/// built on first use, once, and cached; they are read-only too.
/// </para>
/// <para>Dispose it only when no operation uses it any more; the caller owns that lifetime.</para>
/// </summary>
public sealed class SearchImage : IDisposable
{
    private readonly Image<Bgr, byte> _image;
    private readonly Lazy<Image<Gray, byte>> _gray;
    private readonly ConcurrentDictionary<(double Factor, bool Gray), Lazy<CvArray<byte>>> _scaled = new();
    private volatile bool _disposed;

    /// <summary>
    /// Converts a bitmap; the bitmap is not kept and stays owned by the caller.
    /// <para>
    /// GDI+ bitmaps are not safe to read from several threads: call this from the one thread that owns
    /// the bitmap (typically right after capturing the frame), then share the <see cref="SearchImage"/>.
    /// </para>
    /// </summary>
    public SearchImage(Bitmap bitmap)
        : this((bitmap ?? throw new ArgumentNullException(nameof(bitmap))).ToImage<Bgr, byte>())
    {
    }

    /// <summary>Converts the image of a frame; the frame keeps ownership of its bitmap. Same threading rule as the bitmap constructor.</summary>
    public SearchImage(Frame frame) : this((frame ?? throw new ArgumentNullException(nameof(frame))).Image)
    {
    }

    /// <summary>Takes ownership of an already converted image.</summary>
    private SearchImage(Image<Bgr, byte> image)
    {
        _image = image;
        Size = image.Size;
        _gray = new Lazy<Image<Gray, byte>>(() => _image.Convert<Gray, byte>(), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Image size in device pixels.</summary>
    public Size Size { get; }

    /// <summary>The BGR pixels. Read-only: never modify, never change its ROI (use <c>GetSubRect</c> views).</summary>
    internal Image<Bgr, byte> Image
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _image;
        }
    }

    /// <summary>Grayscale copy, built once on first use. Read-only.</summary>
    internal Image<Gray, byte> Gray
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _gray.Value;
        }
    }

    /// <summary>
    /// Copy of the whole image downscaled by <paramref name="factor"/> (0 &lt; factor &lt; 1), in color or grayscale,
    /// built once per (factor, gray) and cached. Read-only.
    /// </summary>
    internal CvArray<byte> GetScaled(double factor, bool gray)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _scaled.GetOrAdd((factor, gray), key => new Lazy<CvArray<byte>>(() =>
        {
            int width = Math.Max(1, (int)Math.Round(Size.Width * key.Factor));
            int height = Math.Max(1, (int)Math.Round(Size.Height * key.Factor));
            return key.Gray
                ? Gray.Resize(width, height, Inter.Area)
                : _image.Resize(width, height, Inter.Area);
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _image.Dispose();
        if (_gray.IsValueCreated)
            _gray.Value.Dispose();
        foreach (Lazy<CvArray<byte>> scaled in _scaled.Values)
        {
            if (scaled.IsValueCreated)
                scaled.Value.Dispose();
        }
    }
}
