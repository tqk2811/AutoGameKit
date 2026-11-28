namespace AutoGameKit.Agent.Enums;

public enum VisionAdviceStatus
{
    /// <summary>The advisor proposed actions.</summary>
    Resolved,

    /// <summary>The advisor looked and has no way out ("bó tay"): stop and tell the user.</summary>
    GaveUp,

    /// <summary>The call itself failed (network, HTTP error, timeout, unparsable answer, refusal).</summary>
    Failed,
}
