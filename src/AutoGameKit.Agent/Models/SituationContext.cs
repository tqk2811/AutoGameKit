namespace AutoGameKit.Agent.Models;

/// <summary>Where the run was when it got stuck. Used as filter (project, module) and as advisor context.</summary>
public sealed record SituationContext
{
    /// <summary>Script project (one store may hold several projects in shared mode).</summary>
    public required string ProjectId { get; init; }

    /// <summary>Game the project automates, optional.</summary>
    public string? GameId { get; init; }

    public string? ModuleId { get; init; }

    public string? NodeId { get; init; }

    /// <summary>Screenshot size in device pixels.</summary>
    public required int ScreenWidth { get; init; }

    public required int ScreenHeight { get; init; }
}
