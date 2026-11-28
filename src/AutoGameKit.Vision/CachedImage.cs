using Emgu.CV;

namespace AutoGameKit.Vision;

/// <summary>
/// A cached template image shared by several searches, disposed when its last holder releases it.
/// The store holds one reference while the image is cached; every <see cref="TemplateLease"/> holds one more.
/// </summary>
internal sealed class CachedImage
{
    private int _references = 1;

    public CachedImage(CvArray<byte> image)
    {
        Image = image;
    }

    public CvArray<byte> Image { get; }

    /// <summary>Adds a reference. Only call while another reference is known to be held (e.g. the store's, under its lock).</summary>
    public void AddReference() => Interlocked.Increment(ref _references);

    /// <summary>Drops a reference; the last one disposes the image.</summary>
    public void Release()
    {
        if (Interlocked.Decrement(ref _references) == 0)
            Image.Dispose();
    }
}
