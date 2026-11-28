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

    /// <summary>Client area in screen coordinates, or null when the window is gone.</summary>
    public static Rectangle? GetClientScreenRect(nint hwnd)
    {
        if (!GetClientRect(hwnd, out RECT client))
            return null;
        POINT origin = default;
        if (!ClientToScreen(hwnd, ref origin))
            return null;
        return new Rectangle(origin.X, origin.Y, client.Right - client.Left, client.Bottom - client.Top);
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
