using AutoGameKit.Runtime.Enums;

namespace AutoGameKit.Runtime.Models;

/// <summary>How a session ended.</summary>
public sealed record RunResult
{
    public required string DeviceKey { get; init; }

    public required SessionState State { get; init; }

    /// <summary>Result of the project graph (returned value or last branch) when <see cref="SessionState.Completed"/>.</summary>
    public string? Result { get; init; }

    /// <summary>Why it did not complete.</summary>
    public string? Message { get; init; }

    public Exception? Error { get; init; }

    public long Steps { get; init; }

    public TimeSpan Elapsed { get; init; }
}
