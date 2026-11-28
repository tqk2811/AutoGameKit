using System.Drawing;

namespace AutoGameKit.Windows.Interfaces;

/// <summary>
/// Delivers mouse and keyboard input to one window. Points are client coordinates of that window
/// (its own coordinate space). Every gesture releases what it pressed, also when cancelled or failing,
/// and a failure while releasing never hides the original exception.
/// </summary>
internal interface IWindowInputSender
{
    Task PressAsync(Point client, TimeSpan hold, CancellationToken cancellationToken);

    Task SwipeAsync(Point from, Point to, TimeSpan duration, TimeSpan step, CancellationToken cancellationToken);

    Task KeyAsync(WindowsKeyCodes.VirtualKey key, char? character, CancellationToken cancellationToken);

    Task TextAsync(string text, TimeSpan charDelay, CancellationToken cancellationToken);
}
