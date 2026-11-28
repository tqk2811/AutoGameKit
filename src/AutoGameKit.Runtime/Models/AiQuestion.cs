using AutoGameKit.Core.Models;

namespace AutoGameKit.Runtime.Models;

/// <summary>Input of <see cref="Interfaces.IAiAdvisor.AskAsync"/>. The frame is only valid during the call.</summary>
public sealed record AiQuestion
{
    public required string DeviceKey { get; init; }

    public string? Module { get; init; }

    public required string NodeId { get; init; }

    public required string Question { get; init; }

    /// <summary>Allowed answers (the choice branches of the node).</summary>
    public required IReadOnlyList<string> Choices { get; init; }

    public Frame? Frame { get; init; }

    public required IReadOnlyDictionary<string, object?> Variables { get; init; }
}
