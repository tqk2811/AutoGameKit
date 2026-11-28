namespace AutoGameKit.Runtime.Models;

/// <summary>A session created by <see cref="RunCoordinator"/>.</summary>
public sealed class SessionEventArgs : EventArgs
{
    public SessionEventArgs(RunSession session)
    {
        Session = session;
    }

    public RunSession Session { get; }
}
