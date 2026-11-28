using Emgu.CV;

namespace AutoGameKit.Vision;

/// <summary>
/// Use of a cached template image: the image stays alive until the lease is disposed, even when the
/// store invalidates or evicts it meanwhile. Read-only: do not modify the image.
/// </summary>
internal sealed class TemplateLease : IDisposable
{
    private CachedImage? _cached;

    public TemplateLease(CachedImage cached)
    {
        cached.AddReference();
        _cached = cached;
        Image = cached.Image;
    }

    public CvArray<byte> Image { get; }

    public void Dispose() => Interlocked.Exchange(ref _cached, null)?.Release();
}
