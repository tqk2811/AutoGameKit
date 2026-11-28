using AutoGameKit.Device.Interfaces;

namespace AutoGameKit.Device.Models;

/// <summary>Outcome of one device in <c>DeviceManager.RunOnEachAsync</c>.</summary>
public sealed record DeviceRunResult
{
    public required IDevice Device { get; init; }

    /// <summary>Null when the work finished; otherwise the exception it threw (including cancellation).</summary>
    public Exception? Error { get; init; }

    public TimeSpan Elapsed { get; init; }

    public bool Succeeded => Error is null;
}
