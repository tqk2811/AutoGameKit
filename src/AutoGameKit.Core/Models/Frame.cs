using System.Drawing;

namespace AutoGameKit.Core.Models;

/// <summary>
/// One screen image captured from a device.
/// <para>
/// Owns <see cref="Image"/>: disposing the frame disposes the bitmap. Call <see cref="DetachImage"/>
/// to take ownership of the bitmap and keep it after the frame is disposed.
/// </para>
/// </summary>
public sealed class Frame : IDisposable
{
    private Bitmap? _image;

    /// <param name="image">Captured image; the frame takes ownership of it.</param>
    /// <param name="deviceKey">Key of the device that produced the image (<c>DeviceInfo.Key</c>).</param>
    /// <param name="capturedAt">Capture time; null uses the current time.</param>
    public Frame(Bitmap image, string deviceKey, DateTimeOffset? capturedAt = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrEmpty(deviceKey);
        _image = image;
        Size = image.Size;
        DeviceKey = deviceKey;
        CapturedAt = capturedAt ?? DateTimeOffset.Now;
    }

    /// <summary>Captured image. Throws once the frame is disposed or the image was detached.</summary>
    public Bitmap Image => _image ?? throw new ObjectDisposedException(nameof(Frame));

    /// <summary>Image size in device pixels, the same coordinate space used for input.</summary>
    public Size Size { get; }

    /// <summary>Key of the device that produced the image.</summary>
    public string DeviceKey { get; }

    /// <summary>When the image was captured.</summary>
    public DateTimeOffset CapturedAt { get; }

    /// <summary>Gives the bitmap to the caller, who must dispose it. The frame no longer owns it.</summary>
    public Bitmap DetachImage()
    {
        Bitmap image = Image;
        _image = null;
        return image;
    }

    public void Dispose()
    {
        _image?.Dispose();
        _image = null;
    }
}
