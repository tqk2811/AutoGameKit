using System.Drawing;
using System.Runtime.InteropServices;

namespace AutoGameKit.Windows;

/// <summary>Win32 calls not exposed by TqkLibrary.WinApi.</summary>
internal static partial class NativeMethods
{
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_KEYUP = 0x0101;
    public const uint WM_CHAR = 0x0102;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const nuint MK_LBUTTON = 0x0001;

    /// <summary>DPI_AWARENESS_CONTEXT_UNAWARE.</summary>
    public static readonly nint DpiAwarenessContextUnaware = -1;

    /// <summary>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: window rects and points in physical pixels.</summary>
    public static readonly nint DpiAwarenessContextPerMonitorV2 = -4;

    public const uint GA_ROOT = 2;

    public const uint INPUT_MOUSE = 0;
    public const uint INPUT_KEYBOARD = 1;
    public const uint MOUSEEVENTF_MOVE = 0x0001;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_UNICODE = 0x0004;

    public const int SM_XVIRTUALSCREEN = 76;
    public const int SM_YVIRTUALSCREEN = 77;
    public const int SM_CXVIRTUALSCREEN = 78;
    public const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint hWnd, out RECT rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint hWnd, ref POINT point);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hWnd, out RECT rect);

    [LibraryImport("user32.dll")]
    public static partial uint MapVirtualKeyW(uint code, uint mapType);

    /// <summary>Returns the previous context, or 0 when <paramref name="context"/> is invalid.</summary>
    [LibraryImport("user32.dll")]
    public static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    public static partial nint GetWindowDpiAwarenessContext(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial nint GetAncestor(nint hWnd, uint flags);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint SendInput(uint count, [In] INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)]
        public MOUSEINPUT Mouse;

        [FieldOffset(0)]
        public KEYBDINPUT Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint Type;
        public INPUTUNION Data;
    }

    /// <summary>Client area size in the window's own coordinates (what mouse messages use), or null when the window is gone.</summary>
    public static Size? GetClientSize(nint hwnd)
        => GetClientRect(hwnd, out RECT client) ? new Size(client.Right - client.Left, client.Bottom - client.Top) : null;

    /// <summary>
    /// Client area in screen coordinates of the calling thread's DPI context (physical pixels inside a
    /// per-monitor-aware scope), or null when the window is gone. Both corners are mapped, so the size
    /// is scaled too when the window is DPI virtualized.
    /// </summary>
    public static Rectangle? GetClientScreenRect(nint hwnd)
    {
        if (!GetClientRect(hwnd, out RECT client))
            return null;
        POINT origin = default;
        POINT corner = new() { X = client.Right, Y = client.Bottom };
        if (!ClientToScreen(hwnd, ref origin) || !ClientToScreen(hwnd, ref corner))
            return null;
        return Rectangle.FromLTRB(origin.X, origin.Y, corner.X, corner.Y);
    }

    /// <summary>Window rectangle (including the frame) in screen coordinates, or null when the window is gone.</summary>
    public static Rectangle? GetWindowScreenRect(nint hwnd)
        => GetWindowRect(hwnd, out RECT rect)
            ? Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)
            : null;

    /// <summary>Packs client coordinates into the lParam of a mouse message.</summary>
    public static nint MakeMouseLParam(Point point) => (nint)((point.Y << 16) | (point.X & 0xFFFF));

    /// <summary>lParam of WM_KEYDOWN/WM_KEYUP: repeat count 1, scan code, extended and transition bits.</summary>
    public static nint MakeKeyLParam(uint virtualKey, bool extended, bool keyUp)
    {
        uint scanCode = MapVirtualKeyW(virtualKey, 0 /* MAPVK_VK_TO_VSC */);
        uint value = 1u | (scanCode << 16);
        if (extended)
            value |= 1u << 24;
        if (keyUp)
            value |= (1u << 30) | (1u << 31);
        return (nint)(int)value;
    }
}
