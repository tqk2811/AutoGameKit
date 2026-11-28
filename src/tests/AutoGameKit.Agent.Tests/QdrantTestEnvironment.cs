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
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
            {
                Assert.Skip($"Qdrant {options.Version} not available ({ex.Message}).");
            }

            return _installDirectory = directory;
        }
        finally
        {
            DownloadLock.Release();
        }
    }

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
