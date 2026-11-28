using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using AutoGameKit.Qdrant.Hosting;
using AutoGameKit.Qdrant.Hosting.Models;

namespace AutoGameKit.Agent.Tests;

public sealed class QdrantBinaryProviderTests
{
    /// <summary>Serves one fixed file for any GET.</summary>
    private sealed class FileHandler(string path) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(path)) });
    }

    [Theory]
    [InlineData("qdrant 1.19.0\n", "1.19.0")]
    [InlineData("qdrant 1.19.0", "1.19.0")]
    [InlineData("something else", null)]
    [InlineData("", null)]
    public void ParseVersion(string output, string? expected) => Assert.Equal(expected, QdrantBinaryProvider.ParseVersion(output));

    [Fact]
    public void TestEnvironment_SkipsOnlyOnNetworkFailures()
    {
        Assert.True(QdrantTestEnvironment.IsNetworkFailure(new HttpRequestException("no route")));
        Assert.True(QdrantTestEnvironment.IsNetworkFailure(new IOException("reset", new SocketException())));
        Assert.False(QdrantTestEnvironment.IsNetworkFailure(new InvalidOperationException("Qdrant download hash mismatch")));
        Assert.False(QdrantTestEnvironment.IsNetworkFailure(new InvalidOperationException("could not run --version")));
        Assert.False(QdrantTestEnvironment.IsNetworkFailure(new IOException("disk full")));
    }

    [Fact]
    public void Options_PinTheSha256OfTheDefaultAsset()
    {
        var options = new QdrantHostOptions { InstallDirectory = "x", ProjectDirectory = "p" };
        Assert.Equal("1.19.0", options.Version);
        Assert.Equal("980cb2e1ae771155cf211da8c0a8a9206b6482bd4effdc4db994d3adb707b087", options.ExpectedSha256);
    }

    [Fact]
    public void Extract_CorruptZip_IsNotBlamedOnARunningQdrant()
    {
        string dir = NewDirectory();
        try
        {
            string zip = Path.Combine(dir, "bad.zip");
            File.WriteAllText(zip, "this is not a zip");
            var provider = new QdrantBinaryProvider(new QdrantHostOptions { InstallDirectory = Path.Combine(dir, "install"), ProjectDirectory = dir }, new HttpClient());

            var ex = Assert.Throws<InvalidOperationException>(() => provider.Extract(zip));
            Assert.DoesNotContain("still running", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Extract_TargetPathIsADirectory_IsNotBlamedOnARunningQdrant()
    {
        string dir = NewDirectory();
        try
        {
            string install = Path.Combine(dir, "install");
            Directory.CreateDirectory(Path.Combine(install, "qdrant.exe"));
            string zip = Path.Combine(dir, "ok.zip");
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("qdrant.exe").Open());
                writer.Write("x");
            }
            var provider = new QdrantBinaryProvider(new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = dir }, new HttpClient());

            var ex = Assert.Throws<InvalidOperationException>(() => provider.Extract(zip));
            Assert.DoesNotContain("still running", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Ensure_DownloadedBinaryReportsAnotherVersion_Throws()
    {
        // The "download" is a zip of the real 1.19.0 binary while 1.18.0 is pinned.
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string dir = NewDirectory();
        try
        {
            string zip = Path.Combine(dir, "q.zip");
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                archive.CreateEntryFromFile(Path.Combine(install, "qdrant.exe"), "qdrant.exe", CompressionLevel.NoCompression);

            using var http = new HttpClient(new FileHandler(zip));
            var options = new QdrantHostOptions { InstallDirectory = Path.Combine(dir, "install"), ProjectDirectory = dir, Version = "1.18.0", ExpectedSha256 = null };
            var provider = new QdrantBinaryProvider(options, http);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.EnsureAsync(TestContext.Current.CancellationToken));
            Assert.Contains("1.19.0", ex.Message);
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(dir);
        }
    }

    private static string NewDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "agk-qbin", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public sealed class QdrantInstanceFileTests
{
    [Fact]
    public void MatchesProcess_ChecksStartTimeAndImagePath()
    {
        using Process self = Process.GetCurrentProcess();
        var instance = new QdrantInstanceFile
        {
            ProcessId = self.Id,
            StartTimeUtc = self.StartTime.ToUniversalTime(),
            ExecutablePath = self.MainModule!.FileName,
            HttpPort = 1,
            GrpcPort = 2,
        };

        Assert.True(QdrantProcessHost.MatchesProcess(instance, self));
        Assert.False(QdrantProcessHost.MatchesProcess(instance with { StartTimeUtc = instance.StartTimeUtc.AddMinutes(-5) }, self));
        Assert.False(QdrantProcessHost.MatchesProcess(instance with { ExecutablePath = @"C:\elsewhere\qdrant.exe" }, self));
    }

    [Fact]
    public async Task Find_InstanceFileLocked_ReturnsNullAndKeepsTheFile()
    {
        string project = QdrantTestEnvironment.NewProjectDirectory();
        try
        {
            var options = new QdrantHostOptions { InstallDirectory = project, ProjectDirectory = project };
            Directory.CreateDirectory(options.DataDirectory);
            string path = Path.Combine(options.DataDirectory, "instance.json");
            File.WriteAllText(path, "{}");
            await using var host = new QdrantProcessHost(options, new HttpClient());

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Null(await host.FindRunningInstanceAsync(TestContext.Current.CancellationToken));

            Assert.True(File.Exists(path));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    [Fact]
    public async Task Find_InstanceFileOfAnotherProcessWithSamePid_IsStale()
    {
        // instance.json naming a live PID that is not the qdrant which wrote it (PID recycled): not reused, file removed.
        string project = QdrantTestEnvironment.NewProjectDirectory();
        try
        {
            var options = new QdrantHostOptions { InstallDirectory = project, ProjectDirectory = project };
            Directory.CreateDirectory(options.DataDirectory);
            string path = Path.Combine(options.DataDirectory, "instance.json");
            using Process self = Process.GetCurrentProcess();
            File.WriteAllText(path, JsonSerializer.Serialize(new QdrantInstanceFile
            {
                ProcessId = self.Id,
                StartTimeUtc = DateTime.UtcNow.AddDays(-1),
                ExecutablePath = @"C:\nowhere\qdrant.exe",
                HttpPort = 1,
                GrpcPort = 2,
            }));
            await using var host = new QdrantProcessHost(options, new HttpClient());

            Assert.Null(await host.FindRunningInstanceAsync(TestContext.Current.CancellationToken));
            Assert.False(File.Exists(path));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }
}

[Trait("Category", "Integration")]
public sealed class QdrantHostSharingTests
{
    [Fact]
    public async Task TwoHostsStartingTheSameProjectInParallel_ShareOneProcess()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            await using var first = new QdrantProcessHost(options, http);
            await using var second = new QdrantProcessHost(options, http);

            QdrantEndpoint[] endpoints = await Task.WhenAll(first.StartAsync(ct), second.StartAsync(ct));

            Assert.Equal(endpoints[0], endpoints[1]);
            Assert.Equal(1, (first.IsOwner ? 1 : 0) + (second.IsOwner ? 1 : 0));
            Assert.True(await first.IsHealthyAsync(endpoints[0], ct));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    [Fact]
    public async Task OwnerExits_ReusingHostEnsureRunning_StartsItAgainOnTheSamePorts()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            var owner = new QdrantProcessHost(options, http);
            QdrantEndpoint endpoint = await owner.StartAsync(ct);
            await using var reuser = new QdrantProcessHost(options, http);
            Assert.Equal(endpoint, await reuser.StartAsync(ct));
            Assert.False(reuser.IsOwner);
            QdrantEndpoint? changed = null;
            reuser.EndpointChanged += (_, e) => changed = e;

            await owner.DisposeAsync();
            Assert.False(await reuser.IsHealthyAsync(endpoint, ct));

            QdrantEndpoint restarted = await reuser.EnsureRunningAsync(ct);

            Assert.True(reuser.IsOwner);
            Assert.Equal(endpoint, restarted);
            Assert.Null(changed);
            Assert.True(await reuser.IsHealthyAsync(restarted, ct));
            // Healthy: a second call is a no-op.
            Assert.Equal(restarted, await reuser.EnsureRunningAsync(ct));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    /// <summary>Health checks take longer than the 2 s probe timeout for the first <c>slowCalls</c> calls.</summary>
    private sealed class SlowHealthHandler(int slowCalls) : DelegatingHandler(new HttpClientHandler())
    {
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.Contains("healthz") && Interlocked.Increment(ref _calls) <= slowCalls)
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task OwnerDispose_InstanceFileOfANewOwner_IsKept()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            var owner = new QdrantProcessHost(options, http);
            await owner.StartAsync(ct);
            string path = Path.Combine(options.DataDirectory, "instance.json");
            // Another tool took over (it thought the owner dead) and wrote its own instance.json.
            QdrantInstanceFile mine = JsonSerializer.Deserialize<QdrantInstanceFile>(File.ReadAllText(path))!;
            string other = JsonSerializer.Serialize(mine with { ProcessId = mine.ProcessId + 4, StartTimeUtc = mine.StartTimeUtc.AddSeconds(30) });
            File.WriteAllText(path, other);

            await owner.DisposeAsync();

            Assert.True(File.Exists(path));
            Assert.Equal(other, File.ReadAllText(path));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    [Fact]
    public async Task Reuse_HealthCheckSlowerThanProbe_WaitsInsteadOfLaunchingAnother()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        using var slowHttp = new HttpClient(new SlowHealthHandler(slowCalls: 2)) { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            await using var owner = new QdrantProcessHost(options, http);
            QdrantEndpoint endpoint = await owner.StartAsync(ct);
            await using var reuser = new QdrantProcessHost(options, slowHttp);

            Assert.Equal(endpoint, await reuser.StartAsync(ct));
            Assert.False(reuser.IsOwner);
            Assert.True(File.Exists(Path.Combine(options.DataDirectory, "instance.json")));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    [Fact]
    public async Task Reuse_LiveInstanceNeverHealthy_ThrowsAndKeepsTheFile()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        using var slowHttp = new HttpClient(new SlowHealthHandler(slowCalls: int.MaxValue)) { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project, ReadyTimeout = TimeSpan.FromSeconds(5) };
        try
        {
            await using var owner = new QdrantProcessHost(options, http);
            await owner.StartAsync(ct);
            await using var reuser = new QdrantProcessHost(options, slowHttp);

            await Assert.ThrowsAsync<TimeoutException>(() => reuser.StartAsync(ct));
            Assert.False(reuser.IsOwner);
            Assert.True(File.Exists(Path.Combine(options.DataDirectory, "instance.json")));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }

    [Fact]
    public async Task RestartOnTakenPorts_RetriesWithNewPorts_AndRaisesEndpointChanged()
    {
        string install = await QdrantTestEnvironment.RequireInstallDirectoryAsync();
        string project = QdrantTestEnvironment.NewProjectDirectory();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var options = new QdrantHostOptions { InstallDirectory = install, ProjectDirectory = project };
        try
        {
            var owner = new QdrantProcessHost(options, http);
            QdrantEndpoint endpoint = await owner.StartAsync(ct);
            await using var reuser = new QdrantProcessHost(options, http);
            await reuser.StartAsync(ct);
            QdrantEndpoint? changed = null;
            reuser.EndpointChanged += (_, e) => changed = e;

            await owner.DisposeAsync();
            // Someone else grabs the old HTTP port: the first start exits at once, the retry picks new ports.
            using var squatter = new TcpListener(IPAddress.Loopback, endpoint.HttpPort);
            squatter.Start();

            QdrantEndpoint restarted = await reuser.EnsureRunningAsync(ct);

            Assert.NotEqual(endpoint.HttpPort, restarted.HttpPort);
            Assert.Equal(restarted, changed);
            Assert.True(await reuser.IsHealthyAsync(restarted, ct));
        }
        finally
        {
            QdrantTestEnvironment.DeleteDirectory(project);
        }
    }
}
