namespace AutoGameKit.Qdrant.Hosting.Models;

/// <summary>
/// How to find, download and start a local <c>qdrant.exe</c> for one script project
/// (Plan 3.4 / 8.1: one Qdrant process per project, data in <c>&lt;project&gt;/qdrant/</c>).
/// </summary>
public sealed record QdrantHostOptions
{
    /// <summary>Pinned Qdrant version, same as the Krag project. An installed binary reporting another version is replaced.</summary>
    public const string DefaultVersion = "1.19.0";

    /// <summary>Release asset for 64-bit Windows.</summary>
    public const string DefaultAssetName = "qdrant-x86_64-pc-windows-msvc.zip";

    /// <summary>
    /// SHA-256 of <see cref="DefaultAssetName"/> for <see cref="DefaultVersion"/>: computed from the real download
    /// (2026-11-28) and equal to the digest GitHub lists for that release asset.
    /// </summary>
    public const string DefaultSha256 = "980cb2e1ae771155cf211da8c0a8a9206b6482bd4effdc4db994d3adb707b087";

    /// <summary>
    /// Characters Qdrant appends below the storage path for the deepest file of a collection
    /// (<c>\collections\{name}\{shard}\segments\{guid}\vector_storage\vectors\status.dat</c>), measured in Krag.
    /// </summary>
    private const int QdrantInternalPathBudget = 150;

    /// <summary>Pinned version, e.g. <c>1.19.0</c>.</summary>
    public string Version { get; init; } = DefaultVersion;

    /// <summary>Folder holding <c>qdrant.exe</c> (debug: <c>src/tools/qdrant</c>, git-ignored).</summary>
    public required string InstallDirectory { get; init; }

    /// <summary>The script project folder: Qdrant data goes to <c>qdrant/</c>, shareable snapshots to <c>snapshots/</c>.</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>Download address of the zip; null = GitHub Releases of <see cref="Version"/>.</summary>
    public Uri? DownloadUri { get; init; }

    /// <summary>
    /// Expected SHA-256 (hex) of the downloaded zip; defaults to <see cref="DefaultSha256"/> (the pinned 1.19.0 asset).
    /// Set it together with <see cref="Version"/>/<see cref="DownloadUri"/>; null = not checked.
    /// </summary>
    public string? ExpectedSha256 { get; init; } = DefaultSha256;

    /// <summary>Fixed HTTP port; null or 0 = pick a free port.</summary>
    public int? HttpPort { get; init; }

    /// <summary>Fixed gRPC port; null or 0 = pick a free port.</summary>
    public int? GrpcPort { get; init; }

    /// <summary>How long to wait for <c>/healthz</c> after starting the process.</summary>
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a host waits for another host (any process) that is starting Qdrant for the same project; covers
    /// a first-time download and <see cref="ReadyTimeout"/>.
    /// </summary>
    public TimeSpan StartLockTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Restore <c>snapshots/*.snapshot</c> when the storage is still empty.</summary>
    public bool RestoreSnapshotsWhenEmpty { get; init; } = true;

    public string ExecutablePath => Path.Combine(InstallDirectory, "qdrant.exe");

    /// <summary><c>&lt;project&gt;/qdrant</c>: everything Qdrant writes (git-ignored).</summary>
    public string DataDirectory => Path.Combine(ProjectDirectory, "qdrant");

    /// <summary><c>&lt;project&gt;/snapshots</c>: exported collection snapshots (can be committed or sent along).</summary>
    public string SnapshotDirectory => Path.Combine(ProjectDirectory, "snapshots");

    public string StoragePath => Path.Combine(DataDirectory, "storage");

    public Uri ResolvedDownloadUri => DownloadUri
        ?? new Uri($"https://github.com/qdrant/qdrant/releases/download/v{Version}/{DefaultAssetName}");

    /// <summary>
    /// qdrant.exe is not <c>longPathAware</c>: past MAX_PATH it fails creating collections with a bare
    /// "os error 3". Checked before starting so the cause is named.
    /// </summary>
    public bool StoragePathFitsMaxPath => Path.GetFullPath(StoragePath).Length + QdrantInternalPathBudget <= 260;
}
