namespace AutoGameKit.Agent.Models;

/// <summary>A search hit: raw similarity plus the rank score that also weighs past replay results.</summary>
public sealed record SituationMatch
{
    public required SituationRecord Record { get; init; }

    /// <summary>Cosine similarity of the embeddings, 0..1.</summary>
    public required float Similarity { get; init; }

    /// <summary><see cref="Similarity"/> times the reliability of the record (see <c>SituationScoring</c>); hits are sorted by it.</summary>
    public required double RankScore { get; init; }
}
