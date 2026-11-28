using System.Collections.Concurrent;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime;

/// <summary>
/// Hourly AI call quota per device (Plan section 7: AI cost grows fast when a device gets stuck often).
/// A sliding one-hour window per device key; shared by every session of a <see cref="RunCoordinator"/>,
/// so restarting a session does not reset its device's quota. Thread-safe.
/// </summary>
public sealed class AiCallLimiter
{
    private static readonly TimeSpan _window = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, DeviceBudget> _budgets = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    /// <param name="callsPerHour">Calls allowed per device in any one hour; 0 disables AI calls.</param>
    public AiCallLimiter(int callsPerHour = 30, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(callsPerHour);
        CallsPerHour = callsPerHour;
        _time = timeProvider ?? TimeProvider.System;
    }

    public int CallsPerHour { get; }

    public IAiCallBudget GetBudget(string deviceKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(deviceKey);
        return _budgets.GetOrAdd(deviceKey, _ => new DeviceBudget(this));
    }

    private sealed class DeviceBudget(AiCallLimiter owner) : IAiCallBudget
    {
        // Oldest first; a refund removes the call of its ticket.
        private readonly LinkedList<(long Id, DateTimeOffset At)> _calls = new();
        private readonly Lock _sync = new();
        private long _nextId;

        public int Remaining
        {
            get
            {
                lock (_sync)
                {
                    Trim();
                    return Math.Max(0, owner.CallsPerHour - _calls.Count);
                }
            }
        }

        public bool TryAcquire(out AiCallTicket ticket)
        {
            lock (_sync)
            {
                Trim();
                if (_calls.Count >= owner.CallsPerHour)
                {
                    ticket = default;
                    return false;
                }
                ticket = new AiCallTicket(++_nextId);
                _calls.AddLast((ticket.Id, owner._time.GetUtcNow()));
                return true;
            }
        }

        public void Refund(AiCallTicket ticket)
        {
            lock (_sync)
            {
                for (LinkedListNode<(long Id, DateTimeOffset At)>? node = _calls.Last; node is not null; node = node.Previous)
                {
                    if (node.Value.Id == ticket.Id)
                    {
                        _calls.Remove(node);
                        return;
                    }
                }
            }
        }

        private void Trim()
        {
            DateTimeOffset since = owner._time.GetUtcNow() - _window;
            while (_calls.First is { } first && first.Value.At <= since)
                _calls.RemoveFirst();
        }
    }
}
