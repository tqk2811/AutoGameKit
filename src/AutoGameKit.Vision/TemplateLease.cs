using Emgu.CV;

namespace AutoGameKit.Vision;

/// <summary>
/// Use of a cached template image: the image stays alive until the lease is disposed, even when the
/// store invalidates or evicts it meanwhile. Read-only: do not modify the image.
/// </summary>
internal sealed class TemplateLease : IDisposable
{
    private readonly CvArray<byte> _image;
    private CachedImage? _cached;

    public TemplateLease(CachedImage cached)
    {
        cached.AddReference();
        _cached = cached;
        _image = cached.Image;
    }

    /// <exception cref="ObjectDisposedException">The lease was disposed: the image may already be released.</exception>
    public CvArray<byte> Image
    {
        get
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _cached) is null, this);
            return _image;
        }
    }

    public void Dispose() => Interlocked.Exchange(ref _cached, null)?.Release();
}
