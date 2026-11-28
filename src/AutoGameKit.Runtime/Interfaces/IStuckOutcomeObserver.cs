using AutoGameKit.Runtime.Enums;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Interfaces;

/// <summary>
/// Optional second interface of an <see cref="IStuckHandler"/>: told what became of each resolution it returned that
/// the session tried (<see cref="StuckResolutionKind.Retry"/>, <see cref="StuckResolutionKind.JumpTo"/>,
/// <see cref="StuckResolutionKind.ExitModule"/>), e.g. to score the stored pattern it came from.
/// <para>
/// Called once per such resolution, on the session's thread, at the next point the outcome is known. Bounded by
/// <see cref="RunOptions.StuckOutcomeTimeout"/> (the token is cancelled then and the session moves on); a failure is
/// logged and never affects the session. Must be thread-safe like the handler.
/// </para>
/// </summary>
public interface IStuckOutcomeObserver
{
    /// <param name="context">The stuck the resolution answered (its <see cref="StuckContext.Frame"/> is null).</param>
    /// <param name="resolution">The very resolution the handler returned (its <see cref="StuckResolution.Tag"/> kept).</param>
    Task OnOutcomeAsync(StuckContext context, StuckResolution resolution, StuckOutcome outcome, CancellationToken cancellationToken);
}
