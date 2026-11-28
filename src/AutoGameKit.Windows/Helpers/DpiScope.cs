namespace AutoGameKit.Windows.Helpers;

/// <summary>
/// Switches the calling thread to a DPI awareness context and restores the previous one on dispose.
/// <para>
/// Window rects and points are reported in the DPI context of the calling thread, and a library
/// caller may run on any thread (whatever the host process declared in its manifest). Every rect,
/// point and capture call of this project runs inside a scope so results do not depend on the host.
/// The scope must not span an <c>await</c>: the context belongs to the thread, and the continuation
/// may run on another one.
/// </para>
/// </summary>
internal readonly struct DpiScope : IDisposable
{
    private readonly nint _previous;

    private DpiScope(nint previous)
    {
        _previous = previous;
    }

    /// <summary>Physical pixels for every window, whatever its own awareness.</summary>
    public static DpiScope PerMonitorV2() => Enter(NativeMethods.DpiAwarenessContextPerMonitorV2);

    /// <summary>The awareness of <paramref name="hwnd"/> itself, so GDI sees the window as it draws itself.</summary>
    public static DpiScope OfWindow(nint hwnd)
    {
        nint context = NativeMethods.GetWindowDpiAwarenessContext(hwnd);
        return context == 0 ? default : Enter(context);
    }

    private static DpiScope Enter(nint context) => new(NativeMethods.SetThreadDpiAwarenessContext(context));

    public void Dispose()
    {
        if (_previous != 0)
            NativeMethods.SetThreadDpiAwarenessContext(_previous);
    }
}
