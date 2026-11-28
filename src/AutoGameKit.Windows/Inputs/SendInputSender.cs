using System.Drawing;
using System.Runtime.InteropServices;
using AutoGameKit.Windows.Helpers;
using AutoGameKit.Windows.Interfaces;

namespace AutoGameKit.Windows.Inputs;

/// <summary>
/// Synthesizes real mouse and keyboard input with <c>SendInput</c>, for games that ignore posted
/// messages. The window is brought to the foreground and client points are converted to screen
/// coordinates. This moves the user's real cursor and types on the real keyboard, so:
/// <list type="bullet">
/// <item>one gesture at a time in the whole process (<see cref="ProcessInputLock"/>): two devices using
/// SendInput run one after the other, never interleaved;</item>
/// <item>the window must be able to take the foreground (Windows refuses when another process is in
/// the middle of user input), otherwise the gesture fails with <see cref="WindowDeviceException"/>.</item>
/// </list>
/// </summary>
internal sealed class SendInputSender : IWindowInputSender
{
    // SendInput drives the one real mouse/keyboard of the session: a process wide lock is the only
    // scope that makes sense, so it is static on purpose.
    private static readonly SemaphoreSlim ProcessInputLock = new(1, 1);

    private readonly nint _hwnd;
    private readonly string _deviceId;

    public SendInputSender(nint hwnd, string deviceId)
    {
        _hwnd = hwnd;
        _deviceId = deviceId;
    }

    public Task PressAsync(Point client, TimeSpan hold, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            Point screen = ToScreen(client);
            Send(Mouse(screen, NativeMethods.MOUSEEVENTF_MOVE));
            Send(Mouse(screen, NativeMethods.MOUSEEVENTF_LEFTDOWN));
            try
            {
                await Task.Delay(hold, cancellationToken);
            }
            finally
            {
                TrySend(Mouse(screen, NativeMethods.MOUSEEVENTF_LEFTUP));
            }
        }, cancellationToken);

    /// <summary>
    /// Drags with the real mouse. The foreground window is checked once, before the gesture starts, not
    /// between moves. When cancelled, the button is released where the cursor is, without a last move.
    /// </summary>
    public Task SwipeAsync(Point from, Point to, TimeSpan duration, TimeSpan step, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            int steps = Math.Max(1, (int)(duration / step));
            Point start = ToScreen(from);
            Point end = ToScreen(to);
            Send(Mouse(start, NativeMethods.MOUSEEVENTF_MOVE));
            Send(Mouse(start, NativeMethods.MOUSEEVENTF_LEFTDOWN));
            Point current = start;
            try
            {
                for (int i = 1; i < steps; i++)
                {
                    await Task.Delay(step, cancellationToken);
                    Point p = new(start.X + (end.X - start.X) * i / steps, start.Y + (end.Y - start.Y) * i / steps);
                    Send(Mouse(p, NativeMethods.MOUSEEVENTF_MOVE));
                    current = p;
                }
                await Task.Delay(step, cancellationToken);
                Send(Mouse(end, NativeMethods.MOUSEEVENTF_MOVE));
                current = end;
            }
            finally
            {
                TrySend(Mouse(current, NativeMethods.MOUSEEVENTF_LEFTUP));
            }
        }, cancellationToken);

    public Task KeyAsync(WindowsKeyCodes.VirtualKey key, char? character, CancellationToken cancellationToken)
        => RunAsync(() =>
        {
            // Real key events go through TranslateMessage, so the window gets its WM_CHAR by itself.
            Send(Key(key, keyUp: false));
            TrySend(Key(key, keyUp: true));
            return Task.CompletedTask;
        }, cancellationToken);

    public Task TextAsync(string text, TimeSpan charDelay, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            foreach (char c in text)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Send(Unicode(c, keyUp: false), Unicode(c, keyUp: true));
                if (charDelay > TimeSpan.Zero)
                    await Task.Delay(charDelay, cancellationToken);
            }
        }, cancellationToken);

    /// <summary>Converts a screen pixel to the 0..65535 range of absolute virtual desktop mouse input.</summary>
    internal static Point ToAbsolute(Point screen, Rectangle virtualScreen)
        => new(
            (int)Math.Round((screen.X - virtualScreen.X) * 65535.0 / Math.Max(1, virtualScreen.Width - 1)),
            (int)Math.Round((screen.Y - virtualScreen.Y) * 65535.0 / Math.Max(1, virtualScreen.Height - 1)));

    private async Task RunAsync(Func<Task> gesture, CancellationToken cancellationToken)
    {
        await ProcessInputLock.WaitAsync(cancellationToken);
        try
        {
            Activate();
            await gesture();
        }
        finally
        {
            ProcessInputLock.Release();
        }
    }

    private void Activate()
    {
        nint root = NativeMethods.GetAncestor(_hwnd, NativeMethods.GA_ROOT);
        if (root == 0)
            throw new WindowDeviceException(_deviceId, "Window no longer exists.");
        if (NativeMethods.GetForegroundWindow() == root)
            return;
        NativeMethods.SetForegroundWindow(root);
        if (NativeMethods.GetForegroundWindow() != root)
            throw new WindowDeviceException(_deviceId, "SendInput needs the window in the foreground, and Windows refused to activate it.");
    }

    private Point ToScreen(Point client)
    {
        using DpiScope scope = DpiScope.PerMonitorV2();
        NativeMethods.POINT point = new() { X = client.X, Y = client.Y };
        if (!NativeMethods.ClientToScreen(_hwnd, ref point))
            throw new WindowDeviceException(_deviceId, "Window no longer exists.");
        return new Point(point.X, point.Y);
    }

    private static NativeMethods.INPUT Mouse(Point screen, uint flags)
    {
        Rectangle virtualScreen;
        using (DpiScope.PerMonitorV2())
        {
            virtualScreen = new Rectangle(
                NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
        }
        Point absolute = ToAbsolute(screen, virtualScreen);
        return new NativeMethods.INPUT
        {
            Type = NativeMethods.INPUT_MOUSE,
            Data = new NativeMethods.INPUTUNION
            {
                Mouse = new NativeMethods.MOUSEINPUT
                {
                    Dx = absolute.X,
                    Dy = absolute.Y,
                    Flags = flags | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK | NativeMethods.MOUSEEVENTF_MOVE,
                },
            },
        };
    }

    private static NativeMethods.INPUT Key(WindowsKeyCodes.VirtualKey key, bool keyUp)
        => new()
        {
            Type = NativeMethods.INPUT_KEYBOARD,
            Data = new NativeMethods.INPUTUNION
            {
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    Vk = (ushort)key.Code,
                    Scan = (ushort)NativeMethods.MapVirtualKeyW(key.Code, 0),
                    Flags = (key.Extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0) | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
                },
            },
        };

    private static NativeMethods.INPUT Unicode(char c, bool keyUp)
        => new()
        {
            Type = NativeMethods.INPUT_KEYBOARD,
            Data = new NativeMethods.INPUTUNION
            {
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    Scan = c,
                    Flags = NativeMethods.KEYEVENTF_UNICODE | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
                },
            },
        };

    private void Send(params NativeMethods.INPUT[] inputs)
    {
        if (!TrySend(inputs))
            throw new WindowDeviceException(_deviceId, $"SendInput failed (error {Marshal.GetLastPInvokeError()}); input may be blocked by a higher integrity window.");
    }

    private static bool TrySend(params NativeMethods.INPUT[] inputs)
        => NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>()) == inputs.Length;
}
