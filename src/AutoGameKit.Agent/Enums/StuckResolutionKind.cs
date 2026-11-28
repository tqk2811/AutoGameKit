namespace AutoGameKit.Agent.Enums;

public enum StuckResolutionKind
{
    /// <summary>A stored pattern is similar enough: replay its actions, then report the outcome.</summary>
    ReplayPattern,

    /// <summary>No pattern; the advisor proposed actions, saved as a new Pending pattern: replay, then report the outcome.</summary>
    NewAdvice,

    /// <summary>The advisor gave up: stop and tell the user.</summary>
    GaveUp,

    /// <summary>No pattern and the device's AI budget is spent; see <c>RetryAfter</c>.</summary>
    QuotaExceeded,

    /// <summary>No pattern and no advisor configured.</summary>
    NoAdvisor,

    /// <summary>No pattern and the advisor call failed.</summary>
    AdvisorFailed,
}
