using AutoGameKit.Core.Models;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Vision;

namespace AutoGameKit.Runtime;

/// <summary>
/// The current screen of one session: captured on demand, converted once to <see cref="SearchImage"/>
/// and shared by every recognition command until an action invalidates it. Used by the session thread only.
/// <para>
/// Owns the frames and images it creates; disposing it releases the current one. A capture (a <c>refresh</c>, or a
/// read after <see cref="Invalidate"/>) disposes the previous frame and image: callers must not keep them across a
/// capture, clone the frame to keep it.
/// </para>
/// </summary>
internal sealed class ScreenCache : IDisposable
{
    private readonly IDevice _device;
    private readonly Func<Frame, SearchImage> _convert;
    private readonly Func<System.Drawing.Bitmap, ulong> _signature;
    private Frame? _frame;
    private SearchImage? _image;

    public ScreenCache(IDevice device) : this(device, static x => new SearchImage(x), ScreenSignature.Compute)
    {
    }

    /// <summary>For tests: replaces the conversion to <see cref="SearchImage"/> and <see cref="ScreenSignature.Compute"/>.</summary>
    internal ScreenCache(IDevice device, Func<Frame, SearchImage> convert, Func<System.Drawing.Bitmap, ulong> signature)
    {
        _device = device;
        _convert = convert;
        _signature = signature;
    }

    /// <summary>Signature of the last captured screen; kept after <see cref="Invalidate"/> (it is what the device last showed).</summary>
    public ulong? LastHash { get; private set; }

    public bool HasScreen => _image is not null;

    /// <summary>The current screen; <paramref name="refresh"/> captures a new one and disposes the previous image and frame.</summary>
    public async Task<SearchImage> GetImageAsync(bool refresh, CancellationToken cancellationToken)
    {
        if (refresh || _image is null)
            await CaptureAsync(cancellationToken);
        return _image!;
    }

    /// <summary>The current frame; <paramref name="refresh"/> captures a new one and disposes the previous image and frame.</summary>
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
        SearchImage? image = null;
        ulong hash;
        try
        {
            // Both read the GDI+ bitmap: do it here, on the thread that just received it.
            image = _convert(frame);
            hash = _signature(frame.Image);
        }
        catch
        {
            // Nothing of a failed capture is kept: release both, the cached screen stays as it was.
            image?.Dispose();
            frame.Dispose();
            throw;
        }
        Invalidate();
        _frame = frame;
        _image = image;
        LastHash = hash;
    }
}
