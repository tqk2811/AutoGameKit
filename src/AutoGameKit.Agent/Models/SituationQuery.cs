namespace AutoGameKit.Agent.Models;

/// <summary>Look-up of similar situations: top-k by cosine similarity, filtered by project (and module when set).</summary>
public sealed record SituationQuery
{
    public required float[] Embedding { get; init; }

    public required string ProjectId { get; init; }

    /// <summary>Restrict to one module; null = whole project.</summary>
    public string? ModuleId { get; init; }

    public int TopK { get; init; } = 5;

    /// <summary>Minimum cosine similarity (0..1) of a hit.</summary>
    public float MinSimilarity { get; init; } = 0.9f;

    /// <summary>Also return <c>Pending</c> (unreviewed AI) situations. Rejected and retired ones are never returned.</summary>
    public bool IncludePending { get; init; } = true;
}
