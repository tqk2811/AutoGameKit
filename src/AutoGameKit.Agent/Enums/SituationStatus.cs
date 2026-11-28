namespace AutoGameKit.Agent.Enums;

/// <summary>Review state of a situation (Plan 4: the user reviews AI-made patterns in the Editor).</summary>
public enum SituationStatus
{
    /// <summary>Saved from an AI answer, not reviewed yet; still replayed so it can earn a score.</summary>
    Pending,

    /// <summary>Accepted by the user.</summary>
    Approved,

    /// <summary>Refused by the user; never replayed.</summary>
    Rejected,

    /// <summary>Failed too often; never replayed (the user can approve it again).</summary>
    Retired,
}
