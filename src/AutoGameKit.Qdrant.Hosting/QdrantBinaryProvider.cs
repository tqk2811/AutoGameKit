using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using AutoGameKit.Qdrant.Hosting.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Qdrant.Hosting;

/// <summary>
/// Makes sure <c>qdrant.exe</c> of the pinned version is installed: missing or another version is replaced by
/// the zip from GitHub Releases (hash checked against <see cref="QdrantHostOptions.ExpectedSha256"/>, pinned by default).
/// A download that still reports another version throws.
/// </summary>
public sealed class QdrantBinaryProvider
{
    /// <summary>How long <c>qdrant.exe --version</c> may take before it is killed.</summary>
    internal static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(10);

    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int ErrorLockViolation = unchecked((int)0x80070021);

    private readonly QdrantHostOptions _options;
    private readonly HttpClient _http;
    private readonly ILogger _logger;

    /// <param name="http">Owned by the caller, not disposed here. Its timeout must allow a ~30 MB download.</param>
    public QdrantBinaryProvider(QdrantHostOptions options, HttpClient http, ILogger? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    /// <summary>Path of a usable qdrant.exe, downloading it first when needed.</summary>
    /// <exception cref="InvalidOperationException">Hash mismatch, extraction failure, or the new binary is not the pinned version.</exception>
    public async Task<string> EnsureAsync(CancellationToken cancellationToken = default)
    {
        string? installed = await ReadInstalledVersionAsync(cancellationToken).ConfigureAwait(false);
        if (installed == _options.Version)
            return _options.ExecutablePath;

        if (installed is null)
            _logger.LogInformation("qdrant.exe not found in {Directory}, downloading {Version}", _options.InstallDirectory, _options.Version);
        else
            _logger.LogWarning("qdrant.exe is {Installed}, pinned {Version}: downloading again", installed, _options.Version);

        await DownloadAndExtractAsync(cancellationToken).ConfigureAwait(false);

        string current = await ReadInstalledVersionAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Downloaded Qdrant but could not run {_options.ExecutablePath} --version.");
        if (current != _options.Version)
        {
            throw new InvalidOperationException(
                $"Downloaded qdrant.exe reports version {current}, pinned {_options.Version}: check QdrantHostOptions.DownloadUri.");
        }
        return _options.ExecutablePath;
    }

    /// <summary>
    /// <c>qdrant.exe --version</c> prints <c>qdrant 1.19.0</c>; null when missing, not runnable, or silent for
    /// <see cref="VersionTimeout"/> (the process tree is then killed).
    /// </summary>
    public async Task<string?> ReadInstalledVersionAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_options.ExecutablePath))
            return null;

        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo
            {
                FileName = _options.ExecutablePath,
                Arguments = "--version",
                WorkingDirectory = _options.InstallDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            _logger.LogWarning(ex, "Could not run {Path} --version", _options.ExecutablePath);
            return null;
        }

        if (process is null)
            return null;

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(VersionTimeout);
            // Both pipes read while waiting, all under the timeout.
            Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                string output = await stdout.ConfigureAwait(false);
                await stderr.ConfigureAwait(false);
                return ParseVersion(output);
            }
            catch (OperationCanceledException)
            {
                KillQuietly(process);
                cancellationToken.ThrowIfCancellationRequested();
                _logger.LogWarning("{Path} --version did not answer within {Seconds} s", _options.ExecutablePath, VersionTimeout.TotalSeconds);
                return null;
            }
        }
    }

    /// <summary><c>qdrant 1.19.0</c> → <c>1.19.0</c>.</summary>
    internal static string? ParseVersion(string output)
    {
        string[] parts = output.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[0].Equals("qdrant", StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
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

            Extract(tempZip);
        }
        finally
        {
            if (File.Exists(tempZip))
                File.Delete(tempZip);
        }
    }

    internal void Extract(string zipPath)
    {
        try
        {
            ZipFile.ExtractToDirectory(zipPath, _options.InstallDirectory, overwriteFiles: true);
        }
        catch (IOException ex) when (ex.HResult is ErrorSharingViolation or ErrorLockViolation)
        {
            throw new InvalidOperationException(
                $"Could not overwrite files in {_options.InstallDirectory}: a file is in use, usually qdrant.exe is still running.", ex);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Could not extract the Qdrant zip into {_options.InstallDirectory}: {ex.Message}", ex);
        }
    }

    internal static void VerifyHash(string path, string expectedHex)
    {
        using var stream = File.OpenRead(path);
        string actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Qdrant download hash mismatch: expected {expectedHex}, got {actual}.");
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
