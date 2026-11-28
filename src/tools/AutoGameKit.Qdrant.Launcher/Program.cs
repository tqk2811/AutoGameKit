using AutoGameKit.Qdrant.Hosting;
using AutoGameKit.Qdrant.Hosting.Models;
using AutoGameKit.Qdrant.Launcher;
using Microsoft.Extensions.Logging;

// Debug helper (Plan 8.1): starts the local Qdrant of a script project and keeps it alive until Ctrl+C.
// Usage: AutoGameKit.Qdrant.Launcher [--project <dir>] [--install <dir>] [--http-port N] [--grpc-port N] [--export] [--verbose]
//   --export: export every collection to <project>/snapshots and exit.
// Defaults: install = src/tools/qdrant, project = src/tools/qdrant/dev-project (both git-ignored).

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.Title = "AutoGameKit Qdrant Launcher";

var arguments = LauncherArguments.Parse(args);
var logger = new ConsoleLogger(arguments.Verbose ? LogLevel.Debug : LogLevel.Information);

try
{
    string sourceRoot = SourceRootLocator.Find()
        ?? throw new InvalidOperationException("Could not find src/ (folder holding AutoGameKit.slnx) from " + AppContext.BaseDirectory);

    var options = new QdrantHostOptions
    {
        InstallDirectory = Path.GetFullPath(arguments.InstallDirectory ?? Path.Combine(sourceRoot, "tools", "qdrant")),
        ProjectDirectory = Path.GetFullPath(arguments.ProjectDirectory ?? Path.Combine(sourceRoot, "tools", "qdrant", "dev-project")),
        HttpPort = arguments.HttpPort,
        GrpcPort = arguments.GrpcPort,
    };
    logger.LogInformation("Qdrant {Version}, project {Project}", options.Version, options.ProjectDirectory);

    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cancellation.Cancel();
    };

    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    await using var host = new QdrantProcessHost(options, http, logger);
    QdrantEndpoint endpoint = await host.StartAsync(cancellation.Token);

    if (arguments.Export)
    {
        IReadOnlyList<string> files = await host.Snapshots.ExportAllAsync(cancellation.Token);
        logger.LogInformation("Exported {Count} snapshot(s) to {Directory}", files.Count, options.SnapshotDirectory);
        return 0;
    }

    logger.LogInformation("Qdrant ready: {Dashboard} (gRPC {Grpc})", new Uri(endpoint.HttpAddress, "dashboard"), endpoint.GrpcPort);
    if (!host.IsOwner)
    {
        logger.LogInformation("Qdrant was started by another tool; leaving it running.");
        return 0;
    }

    logger.LogInformation("Ctrl+C to stop.");
    try
    {
        await Task.Delay(Timeout.Infinite, cancellation.Token);
    }
    catch (OperationCanceledException)
    {
    }

    logger.LogInformation("Stopping Qdrant.");
    return 0;
}
catch (OperationCanceledException)
{
    logger.LogWarning("Cancelled.");
    return 1;
}
catch (Exception ex)
{
    logger.LogError(ex, "Launcher failed");
    return 1;
}
