using AutoGameKit.Agent.Interfaces;

namespace AutoGameKit.Agent.Quotas;

/// <summary>At most N calls per device in any sliding window (default one hour). In memory: the budget restarts with the tool.</summary>
public sealed class SlidingWindowAiQuota : IAiQuota
{
    private readonly int _maxCalls;
    private readonly TimeSpan _window;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _calls = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public SlidingWindowAiQuota(int maxCallsPerWindow, TimeSpan? window = null, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxCallsPerWindow);
        _maxCalls = maxCallsPerWindow;
        _window = window ?? TimeSpan.FromHours(1);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool TryAcquire(string deviceId, out TimeSpan retryAfter)
    {
        ArgumentNullException.ThrowIfNull(deviceId);
        lock (_lock)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            Queue<DateTimeOffset> calls = Prune(deviceId, now);
            if (calls.Count < _maxCalls)
            {
                calls.Enqueue(now);
                retryAfter = TimeSpan.Zero;
                return true;
            }

            retryAfter = calls.Count > 0 ? calls.Peek() + _window - now : _window;
            return false;
        }
    }

    public int GetRemaining(string deviceId)
    {
        lock (_lock)
            return Math.Max(0, _maxCalls - Prune(deviceId, _timeProvider.GetUtcNow()).Count);
    }

    private Queue<DateTimeOffset> Prune(string deviceId, DateTimeOffset now)
    {
        if (!_calls.TryGetValue(deviceId, out Queue<DateTimeOffset>? calls))
            _calls[deviceId] = calls = new Queue<DateTimeOffset>();
        while (calls.Count > 0 && calls.Peek() + _window <= now)
            calls.Dequeue();
        return calls;
    }
}
