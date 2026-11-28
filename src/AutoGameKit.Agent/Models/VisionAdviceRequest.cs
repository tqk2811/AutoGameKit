namespace AutoGameKit.Agent.Models;

/// <summary>What a vision advisor gets: the screenshot and where the run is.</summary>
public sealed record VisionAdviceRequest
{
    /// <summary>PNG of the current screen; its size must be <see cref="SituationContext.ScreenWidth"/> x <see cref="SituationContext.ScreenHeight"/>.</summary>
    public required ReadOnlyMemory<byte> ImagePng { get; init; }

    public required SituationContext Context { get; init; }

    /// <summary>What the run was trying to do (module/node description), optional.</summary>
    public string? Goal { get; init; }

    /// <summary>Recent steps of the run, oldest first, optional.</summary>
    public IReadOnlyList<string>? RecentHistory { get; init; }

    /// <summary>Node ids the advisor may jump to, optional.</summary>
    public IReadOnlyList<string>? AvailableNodes { get; init; }
}
