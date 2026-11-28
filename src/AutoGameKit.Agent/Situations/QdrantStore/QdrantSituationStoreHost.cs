using AutoGameKit.Qdrant.Hosting;
using AutoGameKit.Qdrant.Hosting.Models;
using Microsoft.Extensions.Logging;
using Qdrant.Client;

namespace AutoGameKit.Agent.Situations.QdrantStore;

/// <summary>
/// Opens the situation store in either mode and owns what it opened: the gRPC client, and in local mode the
/// <see cref="QdrantProcessHost"/> (which stops qdrant.exe only if it started it).
/// </summary>
public sealed class QdrantSituationStoreHost : IAsyncDisposable
{
    private readonly QdrantClient _client;
    private readonly QdrantProcessHost? _processHost;

    private QdrantSituationStoreHost(QdrantClient client, QdrantProcessHost? processHost, QdrantSituationStore store)
    {
        _client = client;
        _processHost = processHost;
        Store = store;
    }

    public QdrantSituationStore Store { get; }

    /// <summary>Local mode only: the process host (snapshot export, endpoint); null in shared mode.</summary>
    public QdrantProcessHost? ProcessHost => _processHost;

    /// <param name="http">Local mode: used for download, health checks and snapshots; owned by the caller.</param>
    public static async Task<QdrantSituationStoreHost> OpenAsync(
        QdrantConnectionOptions connection,
        QdrantSituationStoreOptions storeOptions,
        HttpClient http,
        ILoggerFactory? loggerFactory = null,
        SituationScoring? scoring = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(storeOptions);

        QdrantProcessHost? processHost = null;
        QdrantClient client;
        if (connection.Mode == QdrantMode.Local)
        {
            var local = connection.Local ?? throw new ArgumentException("Local mode needs QdrantConnectionOptions.Local.", nameof(connection));
            processHost = new QdrantProcessHost(local, http, loggerFactory?.CreateLogger<QdrantProcessHost>());
            try
            {
                var endpoint = await processHost.StartAsync(cancellationToken).ConfigureAwait(false);
                client = new QdrantClient(endpoint.Host, endpoint.GrpcPort, https: false, apiKey: null, grpcTimeout: connection.GrpcTimeout, loggerFactory: loggerFactory);
            }
            catch
            {
                await processHost.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(connection.Host))
                throw new ArgumentException("Shared mode needs QdrantConnectionOptions.Host.", nameof(connection));
            client = new QdrantClient(connection.Host, connection.GrpcPort, https: connection.UseTls, apiKey: connection.ApiKey, grpcTimeout: connection.GrpcTimeout, loggerFactory: loggerFactory);
        }

        return new QdrantSituationStoreHost(client, processHost, new QdrantSituationStore(client, storeOptions, scoring));
    }

    /// <summary>
    /// Local mode: brings qdrant.exe back when the tool that owned it exited (see
    /// <see cref="QdrantProcessHost.EnsureRunningAsync"/>). Returns false when it had to move to other ports: the
    /// gRPC client of <see cref="Store"/> still targets the old ones, so dispose this host and open a new one.
    /// Shared mode: always true (nothing to restart).
    /// </summary>
    public async Task<bool> EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        if (_processHost is null)
            return true;
        QdrantEndpoint before = _processHost.Endpoint;
        QdrantEndpoint after = await _processHost.EnsureRunningAsync(cancellationToken).ConfigureAwait(false);
        return after.GrpcPort == before.GrpcPort && after.Host == before.Host;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        if (_processHost is not null)
            await _processHost.DisposeAsync().ConfigureAwait(false);
    }
}
