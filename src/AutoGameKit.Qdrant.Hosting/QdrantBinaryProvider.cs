using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using AutoGameKit.Qdrant.Hosting.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Qdrant.Hosting;

/// <summary>
/// Makes sure <c>qdrant.exe</c> of the pinned version is installed: missing or another version is replaced by
/// the zip from GitHub Releases (hash checked when <see cref="QdrantHostOptions.ExpectedSha256"/> is set).
/// </summary>
public sealed class QdrantBinaryProvider
{
    private readonly QdrantHostOptions _options;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    /// <param name="http">Owned by the caller, not disposed here. Its timeout must allow a ~50 MB download.</param>
    public QdrantBinaryProvider(QdrantHostOptions options, HttpClient http, ILogger? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    /// <summary>Path of a usable qdrant.exe, downloading it first when needed.</summary>
    public async Task<string> EnsureAsync(CancellationToken cancellationToken = default)
    {
        string? installed = ReadInstalledVersion();
        if (installed == _options.Version)
            return _options.ExecutablePath;

        if (installed is null)
            _logger.LogInformation("qdrant.exe not found in {Directory}, downloading {Version}", _options.InstallDirectory, _options.Version);
        else
            _logger.LogWarning("qdrant.exe is {Installed}, pinned {Version}: downloading again", installed, _options.Version);

        await DownloadAndExtractAsync(cancellationToken).ConfigureAwait(false);

        string current = ReadInstalledVersion()
            ?? throw new InvalidOperationException($"Downloaded Qdrant but could not run {_options.ExecutablePath} --version.");
        if (current != _options.Version)
            _logger.LogWarning("Downloaded qdrant.exe reports {Current}, pinned {Version}", current, _options.Version);
        return _options.ExecutablePath;
    }

    /// <summary><c>qdrant.exe --version</c> prints <c>qdrant 1.19.0</c>; null when missing or not runnable.</summary>
    public string? ReadInstalledVersion()
    {
        if (!File.Exists(_options.ExecutablePath))
            return null;

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = _options.ExecutablePath,
                Arguments = "--version",
                WorkingDirectory = _options.InstallDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (process is null)
                return null;

            // Read both pipes before waiting, or a full pipe deadlocks the child.
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(10_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            _ = stderr.Result;

            string[] parts = output.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts.Length >= 2 ? parts[1] : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the version of {Path}", _options.ExecutablePath);
            return null;
        }
    }

    private async Task DownloadAndExtractAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_options.InstallDirectory);
        string tempZip = Path.Combine(Path.GetTempPath(), $"qdrant-{_options.Version}-{Guid.NewGuid():N}.zip");
        try
        {
            Uri uri = _options.ResolvedDownloadUri;
            _logger.LogInformation("Downloading {Uri}", uri);
            using (var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = File.Create(tempZip);
                // Token passed to the copy: ResponseHeadersRead leaves the body without HttpClient.Timeout.
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(_options.ExpectedSha256))
                VerifyHash(tempZip, _options.ExpectedSha256);

            try
            {
                ZipFile.ExtractToDirectory(tempZip, _options.InstallDirectory, overwriteFiles: true);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException(
                    $"Could not write into {_options.InstallDirectory}; usually qdrant.exe is still running.", ex);
            }
        }
        finally
        {
            if (File.Exists(tempZip))
                File.Delete(tempZip);
        }
    }

    internal static void VerifyHash(string path, string expectedHex)
    {
        using var stream = File.OpenRead(path);
        string actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Qdrant download hash mismatch: expected {expectedHex}, got {actual}.");
    }
}
