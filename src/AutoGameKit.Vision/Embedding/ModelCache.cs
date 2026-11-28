using System.Collections.Concurrent;
using System.Security.Cryptography;
using AutoGameKit.Vision.Embedding.Models;

namespace AutoGameKit.Vision.Embedding;

/// <summary>
/// Folder of downloaded models. Models are not part of the repository: the first use downloads them,
/// checks size and SHA-256, and keeps them for later runs.
/// <para>
/// Thread- and process-safe: concurrent requests for the same model, from this process or others sharing the
/// folder, wait for one download (a lock file next to the model), and each download writes its own temporary file.
/// </para>
/// </summary>
public sealed class ModelCache
{
    /// <summary>Default for the longest wait on another process's download lock.</summary>
    public static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan _lockRetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Consecutive "access denied" results with no lock file on disk before giving up: a file whose delete is
    /// pending can briefly look absent, but a folder we cannot write to never recovers.
    /// </summary>
    private const int _maxDeniedWithoutFile = 10;

    private const int _errorSharingViolation = 32;
    private const int _errorLockViolation = 33;

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _lockTimeout;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="directory">Cache folder; null uses <see cref="DefaultDirectory"/>.</param>
    /// <param name="httpClient">Client used for downloads; not disposed by the cache.</param>
    /// <param name="lockTimeout">
    /// Longest wait for the download lock held by another process; null uses <see cref="DefaultLockTimeout"/>.
    /// It bounds the wait for the lock only, not the download itself.
    /// </param>
    public ModelCache(string? directory, HttpClient httpClient, TimeSpan? lockTimeout = null)
    {
        Directory = Path.GetFullPath(directory ?? DefaultDirectory);
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _lockTimeout = lockTimeout ?? DefaultLockTimeout;
        if (_lockTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lockTimeout), lockTimeout, "Lock timeout must be positive.");
    }

    /// <summary><c>%LOCALAPPDATA%\AutoGameKit\models</c>.</summary>
    public static string DefaultDirectory
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoGameKit", "models");

    public string Directory { get; }

    /// <summary>Where the model is (or will be) stored.</summary>
    public string GetPath(OnnxModelDescriptor model) => Path.Combine(Directory, model.FileName);

    /// <summary>
    /// True when the model file is present with the expected size. The hash is checked once at download,
    /// not on every start, because hashing hundreds of MB costs seconds.
    /// </summary>
    public bool IsCached(OnnxModelDescriptor model)
    {
        FileInfo file = new(GetPath(model));
        return file.Exists && file.Length == model.Size;
    }

    /// <summary>Path of the model, downloading and verifying it first when missing.</summary>
    /// <param name="progress">Receives the number of bytes downloaded so far.</param>
    /// <exception cref="InvalidDataException">The downloaded file does not match the pinned size or hash.</exception>
    /// <exception cref="TimeoutException">Another process held the download lock longer than the lock timeout.</exception>
    public async Task<string> EnsureAsync(OnnxModelDescriptor model, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        string path = GetPath(model);
        if (IsCached(model))
            return path;

        SemaphoreSlim gate = _locks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            await using FileStream processLock = await AcquireFileLockAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
            // Another process may have finished the download while we waited for the lock.
            if (IsCached(model))
                return path;
            DeleteStalePartialFiles(path);
            await DownloadAsync(model, path, progress, cancellationToken).ConfigureAwait(false);
            return path;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Opens the lock file exclusively, retrying while another process holds it. The file deletes itself on close.
    /// A file lock (rather than a named mutex) is released by the OS if the process dies, and works across awaits.
    /// Only "held by someone else" is retried (sharing violation, or the lock file of a process that just
    /// finished and is pending delete); any other failure (read-only folder, bad path) is thrown at once.
    /// </summary>
    private async Task<FileStream> AcquireFileLockAsync(string lockPath, CancellationToken cancellationToken)
    {
        long deadline = Environment.TickCount64 + (long)_lockTimeout.TotalMilliseconds;
        int deniedWithoutFile = 0;
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is _errorSharingViolation or _errorLockViolation)
            {
                // Held by another process.
            }
            catch (UnauthorizedAccessException) when (File.Exists(lockPath) || ++deniedWithoutFile <= _maxDeniedWithoutFile)
            {
                // The lock file exists and cannot be opened: its owner just closed it and the delete is pending.
            }

            if (Environment.TickCount64 >= deadline)
                throw new TimeoutException($"Timed out after {_lockTimeout} waiting for the model download lock '{lockPath}'.");
            await Task.Delay(_lockRetryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes temporary files left by downloads that died; the caller holds the lock, so none is live.</summary>
    private void DeleteStalePartialFiles(string path)
    {
        string pattern = Path.GetFileName(path) + ".*.part";
        foreach (string stale in System.IO.Directory.EnumerateFiles(Directory, pattern))
        {
            try
            {
                File.Delete(stale);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: a leftover temporary file is only wasted space.
            }
        }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private async Task DownloadAsync(OnnxModelDescriptor model, string path, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        // A unique name: never shares (or deletes) the temporary file of another download.
        string partial = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream target = new(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                byte[] buffer = new byte[1 << 16];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    total += read;
                    progress?.Report(total);
                }
            }

            string actual = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (total != model.Size || !string.Equals(actual, model.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Model '{model.Url}' does not match the pinned file: got {total} bytes, SHA-256 {actual}.");

            try
            {
                File.Move(partial, path, overwrite: true);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && IsCached(model))
            {
                // The target is in use (e.g. loaded by a process that did not take the lock) and has the right size;
                // accept it only when it is also the right file, not just a file of the same length.
                string existing = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(existing, model.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Model file '{path}' is in use and does not match the pinned SHA-256 (got {existing}); it could not be replaced.", ex);
            }
        }
        finally
        {
            if (File.Exists(partial))
                File.Delete(partial);
        }
    }
}
