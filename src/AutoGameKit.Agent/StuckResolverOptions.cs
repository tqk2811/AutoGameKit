namespace AutoGameKit.Agent;

public sealed record StuckResolverOptions
{
    /// <summary>Cosine similarity a stored pattern needs to be replayed (CLIP screens of the same popup are usually above 0.9).</summary>
    public float MinSimilarity { get; init; } = 0.92f;

    public int TopK { get; init; } = 5;

    /// <summary>Restrict the look-up to the current graph: same module, or the project graph only when the module is null.</summary>
    public bool MatchModule { get; init; } = true;

    /// <summary>Replay unreviewed AI patterns (they need replays to earn a score).</summary>
    public bool ReplayPendingPatterns { get; init; } = true;

    /// <summary>
    /// A Pending pattern replayed this many times (successes + failures) without being reviewed is no longer
    /// replayed: an unreviewed AI answer should not keep driving the device forever.
    /// </summary>
    public int MaxPendingReplays { get; init; } = 5;

    /// <summary>
    /// Script project folder: new pattern screenshots are saved as <c>situations/&lt;id&gt;.png</c> under it and
    /// referenced by that relative path. Null = no image saved.
    /// </summary>
    public string? ProjectDirectory { get; init; }
}
