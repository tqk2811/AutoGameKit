namespace AutoGameKit.Qdrant.Hosting.Models;

/// <summary>
/// Written to <c>qdrant/instance.json</c> by whoever started the process, so another tool opening the same
/// project (e.g. the Editor while the debug launcher runs) reuses that Qdrant instead of starting a second
/// one on the same storage (Qdrant locks it).
/// </summary>
internal sealed record QdrantInstanceFile
{
    public required int ProcessId { get; init; }

    public required int HttpPort { get; init; }

    public required int GrpcPort { get; init; }
}
