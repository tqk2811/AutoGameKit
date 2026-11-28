using AutoGameKit.Runtime.Enums;

namespace AutoGameKit.Runtime.Models;

public sealed class SessionStateChangedEventArgs : EventArgs
{
    public SessionStateChangedEventArgs(RunSession session, SessionState previous, SessionState current)
    {
        Session = session;
        Previous = previous;
        Current = current;
    }

    public RunSession Session { get; }

    public SessionState Previous { get; }

    public SessionState Current { get; }
}
