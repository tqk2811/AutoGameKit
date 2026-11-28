using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using AutoGameKit.Qdrant.Hosting;
using AutoGameKit.Qdrant.Hosting.Helpers;
using AutoGameKit.Qdrant.Hosting.Models;

namespace AutoGameKit.Agent.Tests;

public sealed class QdrantHostingTests
{
    [Fact]
    public void FreePortFinder_ReturnsPortNotExcluded()
    {
        int first = FreePortFinder.Find();
        int second = FreePortFinder.Find(first);
        Assert.InRange(first, 1, 65535);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void VerifyHash_Mismatch_Throws()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "qdrant");
            string good = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            QdrantBinaryProvider.VerifyHash(file, good.ToLowerInvariant());
            Assert.Throws<InvalidOperationException>(() => QdrantBinaryProvider.VerifyHash(file, new string('0', 64)));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Options_DefaultDownloadUri_UsesPinnedVersion()
    {
        var options = new QdrantHostOptions { InstallDirectory = "x", ProjectDirectory = "p" };
        Assert.Equal(
            "https://github.com/qdrant/qdrant/releases/download/v1.19.0/qdrant-x86_64-pc-windows-msvc.zip",
            options.ResolvedDownloadUri.ToString());
        Assert.EndsWith(Path.Combine("p", "qdrant"), options.DataDirectory);
    }

    [Fact]
    public void ChildProcessJob_KillsAssignedProcessOnDispose()
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false })!;
        var job = new ChildProcessJob();
        job.Assign(process);
        job.Dispose();
        Assert.True(process.WaitForExit(5000));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Host_StartReuseSnapshotRestore_RoundTrip()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            int pid;
            await using (var host = new QdrantProcessHost(options, http))
            {
                QdrantEndpoint endpoint = await host.StartAsync(ct);
                Assert.True(host.IsOwner);
                pid = int.Parse(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(options.DataDirectory, "instance.json")))
                    .RootElement.GetProperty("ProcessId").GetRawText());

                // Second host on the same project reuses the process and does not own it.
                await using (var second = new QdrantProcessHost(options, http))
                {
                    QdrantEndpoint reused = await second.StartAsync(ct);
                    Assert.False(second.IsOwner);
                    Assert.Equal(endpoint, reused);
                }
                Assert.True(await host.IsHealthyAsync(endpoint, ct));

                using var create = await http.PutAsJsonAsync(new Uri(endpoint.HttpAddress, "collections/demo"),
                    new { vectors = new { size = 4, distance = "Cosine" } }, ct);
                create.EnsureSuccessStatusCode();
                using var upsert = await http.PutAsJsonAsync(new Uri(endpoint.HttpAddress, "collections/demo/points?wait=true"),
                    new { points = new[] { new { id = 1, vector = new[] { 1f, 0f, 0f, 0f } } } }, ct);
                upsert.EnsureSuccessStatusCode();

                IReadOnlyList<string> files = await host.Snapshots.ExportAllAsync(ct);
                Assert.Single(files);
                Assert.True(File.Exists(Path.Combine(project, "snapshots", "demo.snapshot")));
            }

            // Owned process stopped on dispose.
            Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));

            // Fresh storage + snapshot => restored on start.
            QdrantTestEnvironment.DeleteDirectory(options.DataDirectory);
            await using (var restoredHost = new QdrantProcessHost(options, http))
            {
                await restoredHost.StartAsync(ct);
                Assert.Contains("demo", await restoredHost.Snapshots.ListCollectionsAsync(ct));
                using var count = await http.PostAsJsonAsync(new Uri(restoredHost.Endpoint.HttpAddress, "collections/demo/points/count"), new { exact = true }, ct);
                string body = await count.Content.ReadAsStringAsync(ct);
                Assert.Contains("\"count\":1", body);
            }
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }
}
