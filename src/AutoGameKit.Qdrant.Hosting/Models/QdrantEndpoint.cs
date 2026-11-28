namespace AutoGameKit.Qdrant.Hosting.Models;

/// <summary>Where a running Qdrant answers. A local qdrant.exe listens on IPv4 only, so the host is <c>127.0.0.1</c>, never <c>localhost</c>.</summary>
public sealed record QdrantEndpoint
{
    public required string Host { get; init; }

    public required int HttpPort { get; init; }

    public required int GrpcPort { get; init; }

    public Uri HttpAddress => new($"http://{Host}:{HttpPort}/");

    public Uri HealthAddress => new($"http://{Host}:{HttpPort}/healthz");
}
