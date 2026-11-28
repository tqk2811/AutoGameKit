using System.Collections.Concurrent;
using System.Diagnostics;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Device;

/// <summary>
/// Lists devices from every provider, opens each device at most once, and runs work on many devices
/// in parallel.
/// <para>
/// Ownership: devices returned by <see cref="OpenAsync"/> belong to the manager. Callers must not
/// dispose them; use <see cref="CloseAsync"/> or dispose the manager. Providers are not owned.
/// </para>
/// <para>
/// Runtime (phase 3) runs one graph per device: one session per device, every session in parallel.
/// <see cref="RunOnEachAsync"/> is the building block for that: a failure on one device never stops
/// the others.
/// </para>
/// </summary>
public sealed class DeviceManager : IAsyncDisposable
{
    private readonly IReadOnlyList<IDeviceProvider> _providers;
    private readonly ConcurrentDictionary<string, Lazy<Task<IDevice>>> _devices = new();
    private int _disposed;

    public DeviceManager(IEnumerable<IDeviceProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToList();
        if (_providers.Select(x => x.Platform).Distinct().Count() != _providers.Count)
            throw new ArgumentException("Only one provider per platform is allowed.", nameof(providers));
    }

    public IReadOnlyList<IDeviceProvider> Providers => _providers;

    /// <summary>Devices opened and not closed yet (only those whose open finished successfully).</summary>
    public IReadOnlyList<IDevice> OpenDevices => _devices.Values
        .Where(x => x.IsValueCreated && x.Value.IsCompletedSuccessfully)
        .Select(x => x.Value.Result)
        .ToList();

    /// <summary>Lists devices of all providers, querying providers in parallel.</summary>
    public async Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        IReadOnlyList<DeviceInfo>[] lists = await Task.WhenAll(_providers.Select(x => x.ListAsync(cancellationToken)));
        return lists.SelectMany(x => x).ToList();
    }

    /// <summary>
    /// Opens a device, or returns the already opened instance with the same <see cref="DeviceInfo.Key"/>.
    /// Concurrent calls for the same key share one open. A failed open is forgotten so it can be retried.
    /// </summary>
    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        ThrowIfDisposed();
        IDeviceProvider provider = _providers.FirstOrDefault(x => x.Platform == info.Platform)
            ?? throw new InvalidOperationException($"No provider for platform {info.Platform}.");

        // The open itself is not tied to the first caller's token: other callers may be waiting on it.
        Lazy<Task<IDevice>> lazy = _devices.GetOrAdd(info.Key,
            _ => new Lazy<Task<IDevice>>(() => provider.OpenAsync(info, CancellationToken.None)));
        try
        {
            return await lazy.Value.WaitAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            _devices.TryRemove(new KeyValuePair<string, Lazy<Task<IDevice>>>(info.Key, lazy));
            throw;
        }
    }

    /// <summary>Opens every device in <paramref name="infos"/> in parallel.</summary>
    public async Task<IReadOnlyList<IDevice>> OpenAllAsync(IEnumerable<DeviceInfo> infos, CancellationToken cancellationToken = default)
        => await Task.WhenAll(infos.Select(x => OpenAsync(x, cancellationToken)));

    /// <summary>Closes and disposes an opened device. Unknown keys are ignored.</summary>
    public async Task CloseAsync(string deviceKey)
    {
        if (_devices.TryRemove(deviceKey, out Lazy<Task<IDevice>>? lazy) && lazy.IsValueCreated)
        {
            IDevice? device = await TryGetAsync(lazy.Value);
            if (device is not null)
                await device.DisposeAsync();
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> on every device at the same time and waits for all of them.
    /// Exceptions are captured per device instead of being thrown, so one broken device does not stop
    /// the rest; cancelling <paramref name="cancellationToken"/> cancels all.
    /// </summary>
    /// <param name="maxParallel">Upper bound of devices running at once; null means no bound.</param>
    public async Task<IReadOnlyList<DeviceRunResult>> RunOnEachAsync(
        IEnumerable<IDevice> devices,
        Func<IDevice, CancellationToken, Task> work,
        int? maxParallel = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(work);
        if (maxParallel is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxParallel), maxParallel, "Must be positive.");

        using SemaphoreSlim? gate = maxParallel is int n ? new SemaphoreSlim(n, n) : null;
        Task<DeviceRunResult>[] tasks = devices.Select(device => RunOneAsync(device, work, gate, cancellationToken)).ToArray();
        return await Task.WhenAll(tasks);
    }

    private static async Task<DeviceRunResult> RunOneAsync(
        IDevice device, Func<IDevice, CancellationToken, Task> work, SemaphoreSlim? gate, CancellationToken cancellationToken)
    {
        // Leave the caller's thread right away so a work item that blocks before its first await
        // cannot delay the other devices.
        await Task.Yield();
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool entered = false;
        try
        {
            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken);
                entered = true;
                stopwatch.Restart();
            }
            await work(device, cancellationToken);
            return new DeviceRunResult { Device = device, Elapsed = stopwatch.Elapsed };
        }
        catch (Exception ex)
        {
            return new DeviceRunResult { Device = device, Error = ex, Elapsed = stopwatch.Elapsed };
        }
        finally
        {
            if (entered)
                gate!.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        List<Exception> errors = [];
        foreach (string key in _devices.Keys.ToList())
        {
            try
            {
                await CloseAsync(key);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }
        if (errors.Count > 0)
            throw new AggregateException("Some devices failed to close.", errors);
    }

    private static async Task<IDevice?> TryGetAsync(Task<IDevice> task)
    {
        try
        {
            return await task;
        }
        catch
        {
            // Open failed: nothing to dispose.
            return null;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed != 0, this);
}
