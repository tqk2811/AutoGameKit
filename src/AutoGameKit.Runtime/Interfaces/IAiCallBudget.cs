namespace AutoGameKit.Runtime.Interfaces;

/// <summary>Hourly AI call quota of one device (Plan section 7).</summary>
public interface IAiCallBudget
{
    /// <summary>Calls still allowed in the current one-hour window.</summary>
    int Remaining { get; }

    /// <summary>Takes one call from the quota; false when it is used up (do not call AI then).</summary>
    bool TryConsume();

    /// <summary>
    /// Gives back the most recent call taken with <see cref="TryConsume"/>, when it never reached a model
    /// (the advisor failed or was cancelled). Does nothing when no call is counted.
    /// </summary>
    void Refund();
}
