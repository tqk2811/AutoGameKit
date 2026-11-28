using System.Drawing;

namespace AutoGameKit.Windows.Interfaces;

/// <summary>Produces images of one window. Not thread safe: callers capture one at a time.</summary>
internal interface IWindowFrameSource : IDisposable
{
    /// <summary>Size of the images <see cref="Capture"/> returns; empty when unknown yet.</summary>
    Size Size { get; }

    /// <summary>Captures the window; null when the window cannot be captured right now.</summary>
    Bitmap? Capture();
}
