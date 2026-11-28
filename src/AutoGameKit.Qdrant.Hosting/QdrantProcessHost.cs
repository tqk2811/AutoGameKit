using System.Diagnostics;
using System.Text.Json;
using AutoGameKit.Qdrant.Hosting.Helpers;
using AutoGameKit.Qdrant.Hosting.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoGameKit.Qdrant.Hosting;

/// <summary>
/// Local mode of the situation store (Plan 3.4, 8.1): one <c>qdrant.exe</c> per script project, storage in
/// <c>&lt;project&gt;/qdrant/</c>, free ports picked at start.
/// <list type="bullet">
/// <item>A Qdrant already serving this project (found through <c>qdrant/instance.json</c>, checked by PID, start time
/// and exe path) is reused and left running on dispose.</item>
/// <item>Find-or-start runs under a cross-process lock file (<c>qdrant/host.lock</c>), so two tools opening the
/// project at the same time end up on one process.</item>
/// <item>A Qdrant started here lives in a kill-on-close Job Object: it dies with this process even on a crash, and dispose stops it.</item>
/// <item>Auto-picked ports are retried with a new pair (up to 3 starts) when qdrant.exe exits right away (port race).</item>
/// <item>An empty storage is filled from <c>snapshots/*.snapshot</c>.</item>
/// </list>
/// <para>
/// A host that only reuses a Qdrant loses it when the owning tool exits. Call <see cref="EnsureRunningAsync"/>
/// (e.g. before a batch of store calls or after a connection error): when the endpoint no longer answers it starts
/// Qdrant again, becoming the owner, and tries to keep the same ports so existing gRPC clients reconnect.
/// <see cref="EndpointChanged"/> is raised when the ports had to change; clients bound to the old ports must be recreated.
/// </para>
/// </summary>
public sealed class QdrantProcessHost : IAsyncDisposable
{
    private const string InstanceFileName = "instance.json";
    private const string LockFileName = "host.lock";
    private const string ConfigFileName = "qdrant-autogamekit.yaml";
    internal const int MaxStartAttempts = 3;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(1);

    private readonly QdrantHostOptions _options;
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly QdrantBinaryProvider _binaryProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Process? _process;
    /// <summary>What this host wrote to instance.json for <see cref="_process"/>; only that content is deleted on stop.</summary>
    private QdrantInstanceFile? _writtenInstance;
    private ChildProcessJob? _job;
    private QdrantEndpoint? _endpoint;
    private bool _disposed;

    /// <param name="http">Owned by the caller, not disposed here; used for download, health checks and snapshots.</param>
    public QdrantProcessHost(QdrantHostOptions options, HttpClient http, ILogger? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger ?? NullLogger.Instance;
        _binaryProvider = new QdrantBinaryProvider(options, http, _logger);
    }

    /// <summary>Raised by <see cref="EnsureRunningAsync"/> when Qdrant had to be restarted on other ports.</summary>
    public event EventHandler<QdrantEndpoint>? EndpointChanged;

    /// <summary>Endpoint after <see cref="StartAsync"/>.</summary>
    public QdrantEndpoint Endpoint => _endpoint ?? throw new InvalidOperationException("Qdrant host not started.");

    /// <summary>True when this host started the process (and will stop it); false when it reuses one started by someone else.</summary>
    public bool IsOwner => _process is not null;

    /// <summary>Snapshot export/restore for this project's Qdrant; valid after <see cref="StartAsync"/>.</summary>
    public QdrantSnapshotManager Snapshots => new(Endpoint, _options.SnapshotDirectory, _http, _logger);

    private string InstanceFilePath => Path.Combine(_options.DataDirectory, InstanceFileName);

    /// <summary>Reuses or starts Qdrant for the project and waits until it answers its health check.</summary>
    public async Task<QdrantEndpoint> StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _endpoint ?? await StartCoreAsync(preferred: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Health-checks the current endpoint and brings Qdrant back when it is gone (typically: the tool that owned
    /// it exited). Starts it like <see cref="StartAsync"/> when not started yet.
    /// </summary>
    public async Task<QdrantEndpoint> EnsureRunningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        QdrantEndpoint? changed = null;
        QdrantEndpoint endpoint;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            QdrantEndpoint? current = _endpoint;
            if (current is null)
                return await StartCoreAsync(preferred: null, cancellationToken).ConfigureAwait(false);

            bool processAlive = _process is null || !_process.HasExited;
            if (processAlive && await IsHealthyAsync(current, cancellationToken).ConfigureAwait(false))
                return current;

            _logger.LogWarning("Qdrant of {Project} on HTTP {Port} stopped answering; starting it again", _options.ProjectDirectory, current.HttpPort);
            await StopOwnedProcessAsync(lockHeld: false).ConfigureAwait(false);
            _endpoint = null;
            endpoint = await StartCoreAsync(preferred: current, cancellationToken).ConfigureAwait(false);
            if (endpoint.HttpPort != current.HttpPort || endpoint.GrpcPort != current.GrpcPort)
                changed = endpoint;
        }
        finally
        {
            _gate.Release();
        }

        if (changed is not null)
            EndpointChanged?.Invoke(this, changed);
        return endpoint;
    }

    /// <summary>Health check of an endpoint (2 s timeout).</summary>
    public async Task<bool> IsHealthyAsync(QdrantEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(ProbeTimeout);
        try
        {
            using var response = await _http.GetAsync(endpoint.HealthAddress, cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Stops the process only when this host started it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Waits for a start in progress, so the process it launches is not left behind.
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopOwnedProcessAsync(lockHeld: false).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Caller holds <see cref="_gate"/>.</summary>
    private async Task<QdrantEndpoint> StartCoreAsync(QdrantEndpoint? preferred, CancellationToken cancellationToken)
    {
        using ProjectFileLock projectLock = await ProjectFileLock.AcquireAsync(
            Path.Combine(_options.DataDirectory, LockFileName), _options.StartLockTimeout, cancellationToken).ConfigureAwait(false);

        QdrantEndpoint? existing = await FindRunningInstanceAsync(cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            _logger.LogInformation("Reusing Qdrant already running for {Project} on HTTP {Port}", _options.ProjectDirectory, existing.HttpPort);
            return _endpoint = existing;
        }

        if (!_options.StoragePathFitsMaxPath)
        {
            _logger.LogWarning(
                "Qdrant storage path {Path} is too deep for MAX_PATH: creating collections may fail with 'os error 3'. Move the project to a shallower folder.",
                _options.StoragePath);
        }

        string exePath = await _binaryProvider.EnsureAsync(cancellationToken).ConfigureAwait(false);
        bool storageWasEmpty = IsStorageEmpty();

        QdrantEndpoint endpoint;
        try
        {
            endpoint = await LaunchAsync(exePath, preferred, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Someone outside the lock (an older tool) may have started Qdrant on this storage meanwhile.
            existing = await FindRunningInstanceAsync(cancellationToken).ConfigureAwait(false);
            if (existing is null)
                throw;
            _logger.LogWarning(ex, "Starting Qdrant failed but another one now serves {Project}; reusing it", _options.ProjectDirectory);
            return _endpoint = existing;
        }

        try
        {
            WriteInstanceFile(endpoint, exePath);
            _endpoint = endpoint;
            if (storageWasEmpty && _options.RestoreSnapshotsWhenEmpty)
                await Snapshots.RestoreAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await StopOwnedProcessAsync(lockHeld: true).ConfigureAwait(false);
            _endpoint = null;
            throw;
        }

        _logger.LogInformation("Qdrant ready for {Project}: HTTP {Http}, gRPC {Grpc}", _options.ProjectDirectory, endpoint.HttpPort, endpoint.GrpcPort);
        return endpoint;
    }

    /// <summary>
    /// Starts qdrant.exe and waits for its health check. Auto-picked ports that are lost to a race (the process
    /// exits at once) are retried with a new pair; fixed ports are not.
    /// </summary>
    private async Task<QdrantEndpoint> LaunchAsync(string exePath, QdrantEndpoint? preferred, CancellationToken cancellationToken)
    {
        bool fixedPorts = _options.HttpPort is > 0 || _options.GrpcPort is > 0;
        for (int attempt = 1; ; attempt++)
        {
            QdrantEndpoint endpoint = PickEndpoint(attempt == 1 ? preferred : null);
            StartProcess(exePath, endpoint);
            bool ready;
            try
            {
                ready = await WaitUntilReadyAsync(endpoint, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await StopOwnedProcessAsync(lockHeld: true).ConfigureAwait(false);
                throw;
            }

            if (ready)
                return endpoint;

            int exitCode = _process!.ExitCode;
            await StopOwnedProcessAsync(lockHeld: true).ConfigureAwait(false);
            string reason = $"qdrant.exe exited with code {exitCode}: port {endpoint.HttpPort}/{endpoint.GrpcPort} taken, or {_options.StoragePath} is locked by another Qdrant.";
            if (fixedPorts || attempt >= MaxStartAttempts)
                throw new InvalidOperationException(reason + (fixedPorts ? string.Empty : $" Gave up after {attempt} attempts."));
            _logger.LogWarning("{Reason} Retrying with new ports ({Attempt}/{Max})", reason, attempt + 1, MaxStartAttempts);
        }
    }

    private QdrantEndpoint PickEndpoint(QdrantEndpoint? preferred)
    {
        int httpPort = _options.HttpPort is > 0 ? _options.HttpPort.Value : preferred?.HttpPort ?? FreePortFinder.Find();
        int grpcPort = _options.GrpcPort is > 0 ? _options.GrpcPort.Value : preferred?.GrpcPort ?? FreePortFinder.Find(httpPort);
        return new QdrantEndpoint { Host = "127.0.0.1", HttpPort = httpPort, GrpcPort = grpcPort };
    }

    private bool IsStorageEmpty()
    {
        string collections = Path.Combine(_options.StoragePath, "collections");
        return !Directory.Exists(collections) || !Directory.EnumerateFileSystemEntries(collections).Any();
    }

    internal async Task<QdrantEndpoint?> FindRunningInstanceAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(InstanceFilePath))
            return null;

        QdrantInstanceFile? instance;
        try
        {
            instance = JsonSerializer.Deserialize<QdrantInstanceFile>(await File.ReadAllTextAsync(InstanceFilePath, cancellationToken).ConfigureAwait(false));
        }
        catch (JsonException)
        {
            instance = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Being replaced or locked right now: not proof the instance is gone, so the file is left alone.
            _logger.LogDebug(ex, "Could not read {Path}", InstanceFilePath);
            return null;
        }

        if (instance is not null && IsInstanceProcessAlive(instance))
        {
            // The qdrant that wrote the file is alive: a slow health check (busy disk, big storage loading) is no
            // reason to start a second one on the same storage, so wait for it like for a fresh start.
            var endpoint = new QdrantEndpoint { Host = "127.0.0.1", HttpPort = instance.HttpPort, GrpcPort = instance.GrpcPort };
            var stopwatch = Stopwatch.StartNew();
            while (true)
            {
                if (await IsHealthyAsync(endpoint, cancellationToken).ConfigureAwait(false))
                    return endpoint;
                if (!IsInstanceProcessAlive(instance))
                    break;
                if (stopwatch.Elapsed >= _options.ReadyTimeout)
                {
                    throw new TimeoutException(
                        $"Qdrant PID {instance.ProcessId} already serves {_options.ProjectDirectory} (HTTP {instance.HttpPort}) but did not answer its health check within {_options.ReadyTimeout.TotalSeconds:0} s; not starting a second one on the same storage.");
                }
                await Task.Delay(ProbeInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        // Stale file from a crash (or a recycled PID): the process and its storage lock are gone.
        TryDelete(InstanceFilePath);
        return null;
    }

    private static bool IsInstanceProcessAlive(QdrantInstanceFile instance)
    {
        try
        {
            using var process = Process.GetProcessById(instance.ProcessId);
            return !process.HasExited
                && process.ProcessName.Equals("qdrant", StringComparison.OrdinalIgnoreCase)
                && MatchesProcess(instance, process);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Same start time (within 1 s) and same image path: the PID still belongs to the process that wrote the file.</summary>
    internal static bool MatchesProcess(QdrantInstanceFile instance, Process process)
    {
        DateTime started = process.StartTime.ToUniversalTime();
        if ((started - instance.StartTimeUtc).Duration() > StartTimeTolerance)
            return false;
        string? image = process.MainModule?.FileName;
        return image is not null && string.Equals(Path.GetFullPath(image), Path.GetFullPath(instance.ExecutablePath), StringComparison.OrdinalIgnoreCase);
    }

    private void StartProcess(string exePath, QdrantEndpoint endpoint)
    {
        string configPath = WriteConfigFile(endpoint);
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = _options.DataDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--config-path");
        startInfo.ArgumentList.Add(configPath);

        _job = new ChildProcessJob();
        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        // Pipes must be drained or Qdrant blocks once its log fills the pipe buffer.
        _process.OutputDataReceived += (_, e) => LogQdrantLine(e.Data);
        _process.ErrorDataReceived += (_, e) => LogQdrantLine(e.Data);
        _process.Start();
        _job.Assign(_process);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        _logger.LogInformation("Started {Exe} (PID {Pid}) --config-path {Config}", exePath, _process.Id, configPath);
    }

    private void LogQdrantLine(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
            _logger.LogDebug("[qdrant] {Line}", line);
    }

    /// <summary>True when healthy; false when qdrant.exe exited before answering; throws on timeout.</summary>
    private async Task<bool> WaitUntilReadyAsync(QdrantEndpoint endpoint, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < _options.ReadyTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process is { HasExited: true })
                return false;

            if (await IsHealthyAsync(endpoint, cancellationToken).ConfigureAwait(false))
                return true;
            await Task.Delay(ProbeInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Qdrant did not answer its health check within {_options.ReadyTimeout.TotalSeconds:0} s.");
    }

    /// <summary>
    /// Qdrant takes ports and storage path only from a config file (<c>--config-path</c>), so one is written
    /// per start instead of touching <c>config/config.yaml</c> next to the exe.
    /// </summary>
    private string WriteConfigFile(QdrantEndpoint endpoint)
    {
        Directory.CreateDirectory(_options.DataDirectory);
        string configPath = Path.Combine(_options.DataDirectory, ConfigFileName);
        string yaml = $"""
            # Written by AutoGameKit.Qdrant.Hosting on every start; manual edits are overwritten.
            storage:
              storage_path: {ToYamlString(_options.StoragePath)}
              snapshots_path: {ToYamlString(Path.Combine(_options.DataDirectory, "snapshots-tmp"))}
            service:
              host: 127.0.0.1
              http_port: {endpoint.HttpPort}
              grpc_port: {endpoint.GrpcPort}
            telemetry_disabled: true

            """;
        File.WriteAllText(configPath, yaml);
        return configPath;
    }

    /// <summary>Written to a temp file then moved over, so a reader never sees half a file.</summary>
    private void WriteInstanceFile(QdrantEndpoint endpoint, string exePath)
    {
        var instance = new QdrantInstanceFile
        {
            ProcessId = _process!.Id,
            StartTimeUtc = _process.StartTime.ToUniversalTime(),
            ExecutablePath = Path.GetFullPath(exePath),
            HttpPort = endpoint.HttpPort,
            GrpcPort = endpoint.GrpcPort,
        };
        string temp = InstanceFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(instance));
        File.Move(temp, InstanceFilePath, overwrite: true);
        _writtenInstance = instance;
    }

    /// <summary>
    /// Kills the process this host started, then removes instance.json under host.lock, and only when it still
    /// describes that process: another tool may have become the owner meanwhile and written its own.
    /// Caller holds <see cref="_gate"/>; <paramref name="lockHeld"/> = it also holds host.lock.
    /// </summary>
    private async Task StopOwnedProcessAsync(bool lockHeld)
    {
        QdrantInstanceFile? written = _writtenInstance;
        _writtenInstance = null;
        KillOwnedProcess();
        if (written is null)
            return;

        if (lockHeld)
        {
            DeleteInstanceFileIfWritten(written);
            return;
        }

        try
        {
            using ProjectFileLock projectLock = await ProjectFileLock.AcquireAsync(
                Path.Combine(_options.DataDirectory, LockFileName), _options.StartLockTimeout, CancellationToken.None).ConfigureAwait(false);
            DeleteInstanceFileIfWritten(written);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            // A stale file is harmless: readers check PID, start time and exe path.
            _logger.LogWarning(ex, "Could not remove {Path} after stopping Qdrant", InstanceFilePath);
        }
    }

    /// <summary>Caller holds host.lock.</summary>
    private void DeleteInstanceFileIfWritten(QdrantInstanceFile written)
    {
        QdrantInstanceFile? current;
        try
        {
            current = JsonSerializer.Deserialize<QdrantInstanceFile>(File.ReadAllText(InstanceFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return;
        }

        if (current is not null
            && current.ProcessId == written.ProcessId
            && (current.StartTimeUtc - written.StartTimeUtc).Duration() <= StartTimeTolerance)
        {
            TryDelete(InstanceFilePath);
        }
    }

    private void KillOwnedProcess()
    {
        if (_process is null)
            return;

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(10_000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        finally
        {
            _process.Dispose();
            _process = null;
            _job?.Dispose();
            _job = null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Single-quoted YAML keeps backslashes; inner quotes are doubled.</summary>
    private static string ToYamlString(string value) => $"'{value.Replace("'", "''")}'";
}
