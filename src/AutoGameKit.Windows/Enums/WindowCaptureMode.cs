namespace AutoGameKit.Windows.Enums;

/// <summary>How a window is captured.</summary>
public enum WindowCaptureMode
{
    /// <summary>GDI <c>PrintWindow</c>: works for covered windows; some DirectX games return black.</summary>
    PrintWindow,

    /// <summary>GDI <c>BitBlt</c> of the window DC: fast, but the window must be visible on screen.</summary>
    BitBlt,

    /// <summary>Windows Graphics Capture (Windows 10 1809+): handles DirectX games and covered windows.</summary>
    GraphicsCapture,
}
