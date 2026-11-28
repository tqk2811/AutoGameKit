using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Interfaces;

/// <summary>Hourly AI call quota of one device (Plan section 7).</summary>
public interface IAiCallBudget
{
    /// <summary>Calls still allowed in the current one-hour window.</summary>
    int Remaining { get; }

    /// <summary>
    /// Takes one call from the quota; false when it is used up (do not call AI then).
    /// <paramref name="ticket"/> names this very call, for <see cref="Refund"/>.
    /// </summary>
    bool TryAcquire(out AiCallTicket ticket);

    /// <summary>
    /// Gives back the call of <paramref name="ticket"/> when it never reached a model (the advisor failed or was
    /// cancelled). Does nothing when that call is no longer counted (already out of the window, or refunded):
    /// another call is never given back in its place.
    /// </summary>
    void Refund(AiCallTicket ticket);
}
