namespace AutoGameKit.Windows.Enums;

/// <summary>How input reaches a window.</summary>
public enum WindowInputMode
{
    /// <summary>
    /// Posted window messages: no focus needed, the real mouse/keyboard stay free, many windows at once.
    /// Some games ignore it.
    /// </summary>
    PostMessage,

    /// <summary>
    /// Real input with <c>SendInput</c>: brings the window to the foreground and moves the real cursor.
    /// Works with games that read raw input, but only one gesture runs at a time in the whole process.
    /// </summary>
    SendInput,
}
