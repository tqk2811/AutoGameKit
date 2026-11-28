using System.Drawing;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Interfaces;

namespace AutoGameKit.Android.Channels;

/// <summary>
/// Tap, long press, swipe and key over a scrcpy control socket.
/// Written here instead of using the IControlHelper extensions of TqkLibrary.Scrcpy: those send UP
/// only on success, and the library leaves DOWN/UP pairing to the caller. Every DOWN sent here is
/// followed by an UP in finally, so a cancelled run never leaves a finger or key held on the device.
/// </summary>
internal sealed class ScrcpyInput
{
    internal static readonly TimeSpan DefaultPressDuration = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan SwipeStep = TimeSpan.FromMilliseconds(10);

    private readonly IControl _control;
    private readonly string _deviceId;
    private readonly Func<Size?> _screenSize;

    /// <param name="screenSize">Coordinate space of touches; null while scrcpy has no frame size.</param>
    public ScrcpyInput(IControl control, string deviceId, Func<Size?> screenSize)
    {
        _control = control;
        _deviceId = deviceId;
        _screenSize = screenSize;
    }

    public Task TapAsync(Point point, CancellationToken cancellationToken)
        => PressAsync(point, DefaultPressDuration, cancellationToken);

    public async Task PressAsync(Point point, TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Size screen = RequireScreenSize();
        long pointerId = NewPointerId();
        Touch(AndroidMotionEventAction.ACTION_DOWN, pointerId, point, screen);
        bool completed = false;
        try
        {
            await Task.Delay(duration, cancellationToken);
            completed = true;
        }
        finally
        {
            Touch(AndroidMotionEventAction.ACTION_UP, pointerId, point, screen, completed);
        }
    }

    public async Task SwipeAsync(Point from, Point to, TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Size screen = RequireScreenSize();
        long pointerId = NewPointerId();
        Point last = from;
        Touch(AndroidMotionEventAction.ACTION_DOWN, pointerId, from, screen);
        bool completed = false;
        try
        {
            int steps = Math.Max(1, (int)(duration / SwipeStep));
            for (int i = 1; i <= steps; i++)
            {
                await Task.Delay(SwipeStep, cancellationToken);
                last = new Point(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps);
                Touch(AndroidMotionEventAction.ACTION_MOVE, pointerId, last, screen);
            }
            completed = true;
        }
        finally
        {
            Touch(AndroidMotionEventAction.ACTION_UP, pointerId, last, screen, completed);
        }
    }

    public async Task KeyAsync(int androidKeyCode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AndroidKeyCode code = (AndroidKeyCode)androidKeyCode;
        Key(AndroidKeyEventAction.ACTION_DOWN, code);
        bool completed = false;
        try
        {
            await Task.Delay(DefaultPressDuration, cancellationToken);
            completed = true;
        }
        finally
        {
            Key(AndroidKeyEventAction.ACTION_UP, code, completed);
        }
    }

    /// <summary>Sends one touch event.</summary>
    /// <param name="throwOnFailure">
    /// false for an UP sent in finally after the body failed: throwing then would hide the original exception.
    /// </param>
    private void Touch(AndroidMotionEventAction action, long pointerId, Point point, Size screen, bool throwOnFailure = true)
    {
        bool pressed = action != AndroidMotionEventAction.ACTION_UP;
        bool sent = _control.InjectTouchEvent(
            action,
            pointerId,
            new Rectangle(point, screen),
            pressed ? 1f : 0f,
            AndroidMotionEventButton.BUTTON_PRIMARY,
            pressed ? AndroidMotionEventButton.BUTTON_PRIMARY : AndroidMotionEventButton.None);
        if (!sent && throwOnFailure)
            throw new AndroidDeviceException(_deviceId, $"scrcpy failed to inject touch {action}.");
    }

    private void Key(AndroidKeyEventAction action, AndroidKeyCode code, bool throwOnFailure = true)
    {
        if (!_control.InjectKeycode(action, code, 0, AndroidKeyEventMeta.META_NONE) && throwOnFailure)
            throw new AndroidDeviceException(_deviceId, $"scrcpy failed to inject key {code} {action}.");
    }

    private Size RequireScreenSize()
        => _screenSize() ?? throw new AndroidDeviceException(_deviceId, "scrcpy has no screen size yet.");

    private static long NewPointerId() => Random.Shared.Next(1, int.MaxValue);
}
