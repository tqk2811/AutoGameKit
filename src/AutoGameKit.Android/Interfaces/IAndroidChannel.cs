using System.Drawing;

namespace AutoGameKit.Android.Interfaces;

/// <summary>
/// How screen images and input reach the device: plain adb commands or a scrcpy session.
/// App control and screen size queries always go through adb.
/// </summary>
internal interface IAndroidChannel : IAsyncDisposable
{
    /// <summary>Screen size known by the channel itself, or null to ask adb.</summary>
    Size? ScreenSize { get; }

    Task<Bitmap> CaptureAsync(CancellationToken cancellationToken);

    Task TapAsync(Point point, CancellationToken cancellationToken);

    Task LongPressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken);

    Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken);

    Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken);

    Task InputTextAsync(string text, CancellationToken cancellationToken);
}
