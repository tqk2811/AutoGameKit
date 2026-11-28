using System.Drawing;
using AutoGameKit.Windows.Interfaces;

namespace AutoGameKit.Windows.Inputs;

/// <summary>
/// Posts window messages: the window does not need focus and the real mouse/keyboard stay free, so
/// many windows can be driven at once. Some games ignore posted input (they read raw input or poll
/// the real device state); use <see cref="SendInputSender"/> for those.
/// </summary>
internal sealed class PostMessageInputSender : IWindowInputSender
{
    private readonly nint _hwnd;
    private readonly string _deviceId;

    public PostMessageInputSender(nint hwnd, string deviceId)
    {
        _hwnd = hwnd;
        _deviceId = deviceId;
    }

    public async Task PressAsync(Point client, TimeSpan hold, CancellationToken cancellationToken)
    {
        nint lParam = NativeMethods.MakeMouseLParam(client);
        Post(NativeMethods.WM_MOUSEMOVE, 0, lParam);
        Post(NativeMethods.WM_LBUTTONDOWN, NativeMethods.MK_LBUTTON, lParam);
        try
        {
            await Task.Delay(hold, cancellationToken);
        }
        finally
        {
            // Never throws: a failing release must not replace the exception that got us here.
            TryPost(NativeMethods.WM_LBUTTONUP, 0, lParam);
        }
    }

    public async Task SwipeAsync(Point from, Point to, TimeSpan duration, TimeSpan step, CancellationToken cancellationToken)
    {
        int steps = Math.Max(1, (int)(duration / step));
        Post(NativeMethods.WM_LBUTTONDOWN, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(from));
        try
        {
            for (int i = 1; i < steps; i++)
            {
                await Task.Delay(step, cancellationToken);
                Point p = new(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps);
                Post(NativeMethods.WM_MOUSEMOVE, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(p));
            }
            await Task.Delay(step, cancellationToken);
        }
        finally
        {
            // Always release the button, even on cancellation, so the window is not left dragging.
            TryPost(NativeMethods.WM_MOUSEMOVE, NativeMethods.MK_LBUTTON, NativeMethods.MakeMouseLParam(to));
            TryPost(NativeMethods.WM_LBUTTONUP, 0, NativeMethods.MakeMouseLParam(to));
        }
    }

    public Task KeyAsync(WindowsKeyCodes.VirtualKey key, char? character, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Post(NativeMethods.WM_KEYDOWN, key.Code, NativeMethods.MakeKeyLParam(key.Code, key.Extended, keyUp: false));
        try
        {
            // Posted messages skip TranslateMessage, so printable keys also need their WM_CHAR.
            if (character is char c)
                Post(NativeMethods.WM_CHAR, c, NativeMethods.MakeKeyLParam(key.Code, key.Extended, keyUp: false));
        }
        finally
        {
            TryPost(NativeMethods.WM_KEYUP, key.Code, NativeMethods.MakeKeyLParam(key.Code, key.Extended, keyUp: true));
        }
        return Task.CompletedTask;
    }

    /// <summary>Sends each UTF-16 unit as WM_CHAR (posted, so the window gets them in order).</summary>
    public async Task TextAsync(string text, TimeSpan charDelay, CancellationToken cancellationToken)
    {
        foreach (char c in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Post(NativeMethods.WM_CHAR, c, 1);
            if (charDelay > TimeSpan.Zero)
                await Task.Delay(charDelay, cancellationToken);
        }
    }

    private void Post(uint message, nuint wParam, nint lParam)
    {
        if (!NativeMethods.PostMessageW(_hwnd, message, wParam, lParam))
            throw new WindowDeviceException(_deviceId, $"PostMessage 0x{message:X4} failed (window closed?).");
    }

    private void TryPost(uint message, nuint wParam, nint lParam) => NativeMethods.PostMessageW(_hwnd, message, wParam, lParam);
}
