namespace AutoGameKit.Qdrant.Hosting.Models;

/// <summary>
/// Written to <c>qdrant/instance.json</c> by whoever started the process, so another tool opening the same
/// project (e.g. the Editor while the debug launcher runs) reuses that Qdrant instead of starting a second
/// one on the same storage (Qdrant locks it). Start time and executable path guard against a recycled PID.
/// </summary>
internal sealed record QdrantInstanceFile
{
    public required int ProcessId { get; init; }

    /// <summary>Process start time (UTC), compared with the live process of <see cref="ProcessId"/>.</summary>
    public required DateTime StartTimeUtc { get; init; }

    /// <summary>Full path of the qdrant.exe that runs, compared with the live process image.</summary>
    public required string ExecutablePath { get; init; }

    public required int HttpPort { get; init; }

    public required int GrpcPort { get; init; }
}
