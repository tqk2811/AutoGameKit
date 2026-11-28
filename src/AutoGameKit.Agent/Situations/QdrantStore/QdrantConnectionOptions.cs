using AutoGameKit.Qdrant.Hosting.Models;

namespace AutoGameKit.Agent.Situations.QdrantStore;

/// <summary>Plan 8: local Qdrant started by the tool, or a shared Qdrant server used by several machines.</summary>
public enum QdrantMode
{
    /// <summary>Start (or reuse) <c>qdrant.exe</c> for the project through <c>QdrantProcessHost</c>.</summary>
    Local,

    /// <summary>Connect to <see cref="QdrantConnectionOptions.Host"/> with API key + TLS.</summary>
    Shared,
}

/// <summary>Connection to the situation store, e.g. bound from <c>appsettings</c>.</summary>
public sealed record QdrantConnectionOptions
{
    public QdrantMode Mode { get; init; } = QdrantMode.Local;

    /// <summary>Local mode: binary location and project folder. Required when <see cref="Mode"/> is Local.</summary>
    public QdrantHostOptions? Local { get; init; }

    /// <summary>Shared mode: server host name.</summary>
    public string? Host { get; init; }

    /// <summary>Shared mode: gRPC port (Qdrant default 6334).</summary>
    public int GrpcPort { get; init; } = 6334;

    /// <summary>Shared mode: API key; never logged.</summary>
    public string? ApiKey { get; init; }

    /// <summary>Shared mode: HTTPS/TLS for gRPC.</summary>
    public bool UseTls { get; init; } = true;

    public TimeSpan GrpcTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Overrides <see cref="ApiKey"/> in <see cref="object.ToString"/> output.</summary>
    public override string ToString() => $"QdrantConnectionOptions {{ Mode = {Mode}, Host = {Host}, GrpcPort = {GrpcPort}, UseTls = {UseTls}, ApiKey = {(string.IsNullOrEmpty(ApiKey) ? "none" : "***")} }}";
}
