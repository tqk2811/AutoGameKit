using System.Collections.Concurrent;
using AutoGameKit.Runtime.Interfaces;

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
        // Oldest first; a refund removes the newest.
        private readonly LinkedList<DateTimeOffset> _calls = new();
        private readonly Lock _sync = new();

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

        public bool TryConsume()
        {
            lock (_sync)
            {
                Trim();
                if (_calls.Count >= owner.CallsPerHour)
                    return false;
                _calls.AddLast(owner._time.GetUtcNow());
                return true;
            }
        }

        public void Refund()
        {
            lock (_sync)
            {
                if (_calls.Count > 0)
                    _calls.RemoveLast();
            }
        }

        private void Trim()
        {
            DateTimeOffset since = owner._time.GetUtcNow() - _window;
            while (_calls.First is { } first && first.Value <= since)
                _calls.RemoveFirst();
        }
    }
}
