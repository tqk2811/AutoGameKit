namespace AutoGameKit.Agent.Interfaces;

/// <summary>Per-device cap on AI calls per hour (Plan 7: AI cost grows fast when a device keeps getting stuck). Thread-safe.</summary>
public interface IAiQuota
{
    /// <summary>Takes one call from the device's budget; false (and when the next slot frees up) when the budget is spent.</summary>
    bool TryAcquire(string deviceId, out TimeSpan retryAfter);

    /// <summary>Calls the device may still make in the current window.</summary>
    int GetRemaining(string deviceId);
}
