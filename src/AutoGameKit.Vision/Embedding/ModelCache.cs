using System.Collections.Concurrent;
using System.Security.Cryptography;
using AutoGameKit.Vision.Embedding.Models;

namespace AutoGameKit.Vision.Embedding;

/// <summary>
/// Folder of downloaded models. Models are not part of the repository: the first use downloads them,
/// checks size and SHA-256, and keeps them for later runs.
/// <para>Thread-safe: concurrent requests for the same model wait for one download.</para>
/// </summary>
public sealed class ModelCache
{
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="directory">Cache folder; null uses <see cref="DefaultDirectory"/>.</param>
    /// <param name="httpClient">Client used for downloads; not disposed by the cache.</param>
    public ModelCache(string? directory, HttpClient httpClient)
    {
        Directory = Path.GetFullPath(directory ?? DefaultDirectory);
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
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
            if (IsCached(model))
                return path;
            await DownloadAsync(model, path, progress, cancellationToken).ConfigureAwait(false);
            return path;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task DownloadAsync(OnnxModelDescriptor model, string path, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string partial = path + ".part";
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream target = new(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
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

            File.Move(partial, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial))
                File.Delete(partial);
        }
    }
}
