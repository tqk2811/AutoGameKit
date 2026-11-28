using AutoGameKit.Vision;

namespace AutoGameKit.Agent.Models;

/// <summary>Input of <c>StuckResolver.ResolveAsync</c>: the current screen twice (pixels for the embedder, PNG for the advisor/thumbnail) plus context.</summary>
public sealed record StuckResolverRequest
{
    /// <summary>Embedded with <c>IImageEmbedder</c>; owned by the caller.</summary>
    public required SearchImage Image { get; init; }

    /// <summary>Same frame as PNG (sent to the advisor, saved as the pattern image).</summary>
    public required ReadOnlyMemory<byte> ImagePng { get; init; }

    public required SituationContext Context { get; init; }

    /// <summary>Device id for the AI quota.</summary>
    public required string DeviceId { get; init; }

    public string? Goal { get; init; }

    public IReadOnlyList<string>? RecentHistory { get; init; }

    public IReadOnlyList<string>? AvailableNodes { get; init; }
}
