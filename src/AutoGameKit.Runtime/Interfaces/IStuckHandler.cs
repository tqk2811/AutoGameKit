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
    /// Returns how to get out. <paramref name="context"/> and its frame are only valid during the call:
    /// clone the frame to keep it.
    /// </summary>
    Task<StuckResolution> HandleAsync(StuckContext context, CancellationToken cancellationToken);
}
