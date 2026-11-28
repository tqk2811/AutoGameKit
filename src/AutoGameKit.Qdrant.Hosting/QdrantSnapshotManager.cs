using System.Net.Http.Headers;
using System.Text.Json;
using AutoGameKit.Qdrant.Hosting.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Qdrant.Hosting;

/// <summary>
/// Exports every collection to <c>snapshots/&lt;collection&gt;.snapshot</c> and restores them, through the Qdrant
/// REST API. <c>qdrant/</c> is binary and git-ignored; the snapshot files are what gets shared (Plan 3.4).
/// </summary>
public sealed class QdrantSnapshotManager
{
    public const string SnapshotExtension = ".snapshot";

    private readonly QdrantEndpoint _endpoint;
    private readonly string _snapshotDirectory;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    public QdrantSnapshotManager(QdrantEndpoint endpoint, string snapshotDirectory, HttpClient http, ILogger logger)
    {
        _endpoint = endpoint;
        _snapshotDirectory = snapshotDirectory;
        _http = http;
        _logger = logger;
    }

    /// <summary>Writes one snapshot file per collection, replacing older files. Returns the written paths.</summary>
    public async Task<IReadOnlyList<string>> ExportAllAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_snapshotDirectory);
        var written = new List<string>();
        foreach (string collection in await ListCollectionsAsync(cancellationToken).ConfigureAwait(false))
        {
            string escaped = Uri.EscapeDataString(collection);
            using JsonDocument created = await SendJsonAsync(HttpMethod.Post, $"collections/{escaped}/snapshots?wait=true", null, cancellationToken).ConfigureAwait(false);
            string snapshotName = created.RootElement.GetProperty("result").GetProperty("name").GetString()
                ?? throw new InvalidOperationException("Qdrant returned a snapshot without a name.");
            string snapshotPath = $"collections/{escaped}/snapshots/{Uri.EscapeDataString(snapshotName)}";

            string target = Path.Combine(_snapshotDirectory, collection + SnapshotExtension);
            string temp = target + ".tmp";
            using (var response = await _http.GetAsync(new Uri(_endpoint.HttpAddress, snapshotPath), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var file = File.Create(temp);
                await source.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
            File.Move(temp, target, overwrite: true);
            written.Add(target);

            // The copy inside Qdrant's own snapshot folder is no longer needed.
            using (await SendJsonAsync(HttpMethod.Delete, snapshotPath + "?wait=true", null, cancellationToken).ConfigureAwait(false))
            {
            }

            _logger.LogInformation("Exported Qdrant collection {Collection} to {Path}", collection, target);
        }

        return written;
    }

    /// <summary>Uploads every <c>snapshots/*.snapshot</c> into the collection named after the file. Returns the restored names.</summary>
    public async Task<IReadOnlyList<string>> RestoreAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_snapshotDirectory))
            return [];

        var restored = new List<string>();
        foreach (string file in Directory.EnumerateFiles(_snapshotDirectory, "*" + SnapshotExtension))
        {
            string collection = Path.GetFileNameWithoutExtension(file);
            await using var stream = File.OpenRead(file);
            using var content = new MultipartFormDataContent();
            var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(fileContent, "snapshot", Path.GetFileName(file));

            using JsonDocument _ = await SendJsonAsync(
                HttpMethod.Post,
                $"collections/{Uri.EscapeDataString(collection)}/snapshots/upload?priority=snapshot&wait=true",
                content,
                cancellationToken).ConfigureAwait(false);
            restored.Add(collection);
            _logger.LogInformation("Restored Qdrant collection {Collection} from {Path}", collection, file);
        }

        return restored;
    }

    public async Task<IReadOnlyList<string>> ListCollectionsAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument document = await SendJsonAsync(HttpMethod.Get, "collections", null, cancellationToken).ConfigureAwait(false);
        return document.RootElement.GetProperty("result").GetProperty("collections").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!)
            .ToList();
    }

    private async Task<JsonDocument> SendJsonAsync(HttpMethod method, string relative, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(_endpoint.HttpAddress, relative)) { Content = content };
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Qdrant {method} {relative} failed with {(int)response.StatusCode}: {body}", null, response.StatusCode);
        return JsonDocument.Parse(body);
    }
}
