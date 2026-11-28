using AutoGameKit.Qdrant.Hosting;
using AutoGameKit.Qdrant.Hosting.Models;

namespace AutoGameKit.Agent.Tests;

/// <summary>
/// Real-Qdrant integration tests: qdrant.exe comes from <c>AUTOGAMEKIT_QDRANT_INSTALL_DIR</c> or
/// <c>src/tools/qdrant</c>; when missing it is downloaded once. No binary and no network = the test is skipped.
/// Set <c>AUTOGAMEKIT_SKIP_QDRANT_TESTS=1</c> to skip them on purpose.
/// </summary>
internal static class QdrantTestEnvironment
{
    private static readonly SemaphoreSlim DownloadLock = new(1, 1);
    private static string? _installDirectory;

    public static async Task<string> RequireInstallDirectoryAsync()
    {
        if (Environment.GetEnvironmentVariable("AUTOGAMEKIT_SKIP_QDRANT_TESTS") == "1")
            Assert.Skip("AUTOGAMEKIT_SKIP_QDRANT_TESTS=1");

        await DownloadLock.WaitAsync();
        try
        {
            if (_installDirectory is not null)
                return _installDirectory;

            string directory = Environment.GetEnvironmentVariable("AUTOGAMEKIT_QDRANT_INSTALL_DIR")
                ?? Path.Combine(FindSourceRoot(), "tools", "qdrant");
            var options = new QdrantHostOptions { InstallDirectory = directory, ProjectDirectory = Path.GetTempPath() };
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var provider = new QdrantBinaryProvider(options, http);
            try
            {
                await provider.EnsureAsync();
            }
            catch (Exception ex) when (IsNetworkFailure(ex))
            {
                // Only "no binary and no network" skips; a hash mismatch or a binary that cannot run --version fails.
                Assert.Skip($"Qdrant {options.Version} not installed and not downloadable ({ex.Message}).");
            }

            return _installDirectory = directory;
        }
        finally
        {
            DownloadLock.Release();
        }
    }

    /// <summary>HTTP failure, download timeout, or a socket dropped mid-download.</summary>
    internal static bool IsNetworkFailure(Exception ex)
        => ex is HttpRequestException
            || (ex is TaskCanceledException && !TestContext.Current.CancellationToken.IsCancellationRequested)
            || (ex is IOException && ex.InnerException is System.Net.Sockets.SocketException);

    /// <summary>Short temp folder: qdrant.exe is not long-path aware.</summary>
    public static string NewProjectDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "agk-q", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static void DeleteDirectory(string directory)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(200);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    private static string FindSourceRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AutoGameKit.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("AutoGameKit.slnx not found above " + AppContext.BaseDirectory);
    }
}
