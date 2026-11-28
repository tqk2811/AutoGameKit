namespace AutoGameKit.Runtime.Models;

/// <summary>A stuck situation and how it was resolved (to show in the Editor, or for the Agent to learn from).</summary>
public sealed class StuckEventArgs : EventArgs
{
    public StuckEventArgs(RunSession session, StuckContext context, StuckResolution resolution)
    {
        Session = session;
        Context = context;
        Resolution = resolution;
    }

    public RunSession Session { get; }

    /// <summary>The context given to the handler; its frame is already disposed (null here).</summary>
    public StuckContext Context { get; }

    public StuckResolution Resolution { get; }
}
