using System.Drawing;

namespace AutoGameKit.Android.Interfaces;

/// <summary>
/// How screen images and input reach the device: plain adb commands or a scrcpy session.
/// App control and screen size queries always go through adb.
/// <para>
/// Coordinate contract: <see cref="CaptureAsync"/> returns images in the same pixel space that the
/// input methods take. When <see cref="ScreenSize"/> is not null, it is the size of those images (for
/// scrcpy: the decoded video size, which follows rotation); input points are in that space and the
/// channel maps them to the device. When it is null, the space is the rotated display size reported
/// by adb.
/// </para>
/// </summary>
internal interface IAndroidChannel : IAsyncDisposable
{
    /// <summary>Screen size known by the channel itself, or null to ask adb.</summary>
    Size? ScreenSize { get; }

    /// <summary>False once the channel's own connection is lost (scrcpy session ended).</summary>
    bool IsAlive { get; }

    /// <summary>Raised once when the channel's own connection is lost (not on dispose).</summary>
    event EventHandler? Disconnected;

    Task<Bitmap> CaptureAsync(CancellationToken cancellationToken);

    Task TapAsync(Point point, CancellationToken cancellationToken);

    Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken);

    Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken);

    Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken);

    Task InputTextAsync(string text, CancellationToken cancellationToken);
}
