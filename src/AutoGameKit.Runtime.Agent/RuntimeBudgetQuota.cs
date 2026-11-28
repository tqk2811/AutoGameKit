using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// The Agent quota of ONE stuck call, backed by the Runtime budget of its device: remembers the ticket it took so
/// the handler can refund exactly that call. Not shared between calls.
/// </summary>
internal sealed class RuntimeBudgetQuota : IAiQuota
{
    private readonly IAiCallBudget _budget;
    private readonly object _lock = new();
    private AiCallTicket? _ticket;

    public RuntimeBudgetQuota(IAiCallBudget budget) => _budget = budget ?? throw new ArgumentNullException(nameof(budget));

    /// <summary>The call taken from the budget, null when none was.</summary>
    public AiCallTicket? Ticket
    {
        get { lock (_lock) return _ticket; }
    }

    public bool TryAcquire(string deviceId, out TimeSpan retryAfter)
    {
        lock (_lock)
        {
            // One stuck call asks AI at most once; never take a second unit for it.
            if (_ticket is null && _budget.TryAcquire(out AiCallTicket ticket))
            {
                _ticket = ticket;
                retryAfter = TimeSpan.Zero;
                return true;
            }
        }
        // The Runtime budget does not tell when a slot frees up.
        retryAfter = TimeSpan.Zero;
        return false;
    }

    public int GetRemaining(string deviceId) => _budget.Remaining;

    /// <summary>Gives the taken call back (at most once).</summary>
    public void Refund()
    {
        AiCallTicket? ticket;
        lock (_lock)
        {
            ticket = _ticket;
            _ticket = null;
        }
        if (ticket is AiCallTicket value)
            _budget.Refund(value);
    }
}
