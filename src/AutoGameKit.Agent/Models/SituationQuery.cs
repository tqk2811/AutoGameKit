namespace AutoGameKit.Agent.Models;

/// <summary>Look-up of similar situations: top-k by cosine similarity, filtered by project (and module when set).</summary>
public sealed record SituationQuery
{
    public required float[] Embedding { get; init; }

    public required string ProjectId { get; init; }

    /// <summary>
    /// Module to restrict to. With <see cref="MatchModule"/> false, null means the whole project (any module).
    /// With <see cref="MatchModule"/> true, null means the project graph only (situations saved without a module).
    /// </summary>
    public string? ModuleId { get; init; }

    /// <summary>
    /// True: only situations whose module equals <see cref="ModuleId"/>, a null one being the project graph.
    /// False: a non-null <see cref="ModuleId"/> still restricts to that module; null searches every module.
    /// </summary>
    public bool MatchModule { get; init; }

    /// <summary>True when the search filters on the module (<see cref="MatchModule"/> or a non-null <see cref="ModuleId"/>).</summary>
    public bool FiltersModule => MatchModule || ModuleId is not null;

    public int TopK { get; init; } = 5;

    /// <summary>Minimum cosine similarity (0..1) of a hit.</summary>
    public float MinSimilarity { get; init; } = 0.9f;

    /// <summary>Also return <c>Pending</c> (unreviewed AI) situations. Rejected and retired ones are never returned.</summary>
    public bool IncludePending { get; init; } = true;
}
