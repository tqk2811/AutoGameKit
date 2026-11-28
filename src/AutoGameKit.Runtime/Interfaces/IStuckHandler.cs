using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Interfaces;

/// <summary>
/// Decides what a session does when it is stuck (Plan section 4: Vision, then the situation store, then AI).
/// The default (<see cref="Stuck.DefaultStuckHandler"/>) only reports; the Agent project plugs in RAG and AI.
/// <para>Called from many sessions at once: must be thread-safe.</para>
/// </summary>
public interface IStuckHandler
{
    /// <summary>
    /// Returns how to get out. The frame of <paramref name="context"/> is the handler's own copy, disposed when the
    /// returned task ends: clone it to keep it longer. Points of the replay actions are normalized 0..1 to the frame
    /// size (see <see cref="ReplayAction"/>).
    /// <para>
    /// Bounded by <see cref="RunOptions.StuckHandlerTimeout"/>: <paramref name="cancellationToken"/> is cancelled
    /// then, and a call that has not returned is abandoned as unresolved. Once the token is cancelled the handler
    /// MUST stop acting on the device (the session has already moved on); it may still finish reading its frame.
    /// </para>
    /// </summary>
    Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken);
}
