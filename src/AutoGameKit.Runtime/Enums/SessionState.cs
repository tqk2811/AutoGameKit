namespace AutoGameKit.Runtime.Enums;

public enum SessionState
{
    /// <summary>Created, not started yet.</summary>
    Pending,

    Running,

    /// <summary>Paused between two steps.</summary>
    Paused,

    /// <summary>Waiting for the <see cref="Interfaces.IStuckHandler"/>.</summary>
    HandlingStuck,

    /// <summary>Reached a return (or an unconnected result branch) of the project graph.</summary>
    Completed,

    /// <summary>Stopped by the user, by cancellation, or by a stuck handler asking to stop.</summary>
    Stopped,

    /// <summary>Stuck and nothing could get it out.</summary>
    Stuck,

    /// <summary>The device disconnected.</summary>
    DeviceLost,

    /// <summary>An engine error that is not a command failure.</summary>
    Faulted,
}
