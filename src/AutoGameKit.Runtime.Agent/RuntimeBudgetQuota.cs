using AutoGameKit.Agent.Interfaces;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime.Agent;

/// <summary>
/// The Agent quota of ONE stuck call, backed by the Runtime budget of its device: remembers the ticket it took so
/// the handler can refund exactly that call. Not shared between calls.
/// <para>Once <see cref="MarkReachedModel"/> is called (the advisor's request is about to go out, so the model may be
/// billing) the call is spent: <see cref="Refund"/> no longer gives it back, whatever happens after (the advisor throws,
/// a cancel), unless the advisor answers that the model surely never ran (<see cref="ClearReachedModel"/>).</para>
/// </summary>
internal sealed class RuntimeBudgetQuota : IAiQuota
{
    private readonly IAiCallBudget _budget;
    private readonly object _lock = new();
    private AiCallTicket? _ticket;
    private bool _reachedModel;

    public RuntimeBudgetQuota(IAiCallBudget budget) => _budget = budget ?? throw new ArgumentNullException(nameof(budget));

    /// <summary>The call taken from the budget, null when none was.</summary>
    public AiCallTicket? Ticket
    {
        get { lock (_lock) return _ticket; }
    }

    /// <summary>True once the request was sent (the model may have run): the call can no longer be refunded.</summary>
    public bool ReachedModel
    {
        get { lock (_lock) return _reachedModel; }
    }

    /// <summary>The advisor's request is being sent: keep the call counted.</summary>
    public void MarkReachedModel()
    {
        lock (_lock)
            _reachedModel = true;
    }

    /// <summary>The advisor answered that its request never reached the model: the call may be refunded again.</summary>
    public void ClearReachedModel()
    {
        lock (_lock)
            _reachedModel = false;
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

    /// <summary>Gives the taken call back (at most once), unless the model was reached. True when it was given back.</summary>
    public bool Refund()
    {
        AiCallTicket? ticket;
        lock (_lock)
        {
            if (_reachedModel)
                return false;
            ticket = _ticket;
            _ticket = null;
        }
        if (ticket is not AiCallTicket value)
            return false;
        _budget.Refund(value);
        return true;
    }
}
