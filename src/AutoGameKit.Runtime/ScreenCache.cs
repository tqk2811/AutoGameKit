using AutoGameKit.Core.Models;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Vision;

namespace AutoGameKit.Runtime;

/// <summary>
/// The current screen of one session: captured on demand, converted once to <see cref="SearchImage"/>
/// and shared by every recognition command until an action invalidates it. Used by the session thread only.
/// <para>Owns the frames and images it creates; disposing it releases the current one.</para>
/// </summary>
internal sealed class ScreenCache : IDisposable
{
    private readonly IDevice _device;
    private Frame? _frame;
    private SearchImage? _image;

    public ScreenCache(IDevice device)
    {
        _device = device;
    }

    /// <summary>Signature of the last captured screen; kept after <see cref="Invalidate"/> (it is what the device last showed).</summary>
    public ulong? LastHash { get; private set; }

    public bool HasScreen => _image is not null;

    public async Task<SearchImage> GetImageAsync(bool refresh, CancellationToken cancellationToken)
    {
        if (refresh || _image is null)
            await CaptureAsync(cancellationToken);
        return _image!;
    }

    public async Task<Frame> GetFrameAsync(bool refresh, CancellationToken cancellationToken)
    {
        if (refresh || _frame is null)
            await CaptureAsync(cancellationToken);
        return _frame!;
    }

    /// <summary>Forgets the cached screen: the next read captures again (call after acting on the device).</summary>
    public void Invalidate()
    {
        _image?.Dispose();
        _image = null;
        _frame?.Dispose();
        _frame = null;
    }

    public void Dispose() => Invalidate();

    private async Task CaptureAsync(CancellationToken cancellationToken)
    {
        Frame frame = await _device.CaptureAsync(cancellationToken);
        SearchImage image;
        ulong hash;
        try
        {
            // Both read the GDI+ bitmap: do it here, on the thread that just received it.
            image = new SearchImage(frame);
            hash = ScreenSignature.Compute(frame.Image);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
        Invalidate();
        _frame = frame;
        _image = image;
        LastHash = hash;
    }
}
