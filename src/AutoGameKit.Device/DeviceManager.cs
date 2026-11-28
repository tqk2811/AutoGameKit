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
/// Each device key has one entry that moves Opening → Open, Opening → Faulted (removed at once, so the
/// next call retries) or Opening/Open → Closed (by <see cref="CloseAsync"/>, <see cref="DisposeAsync"/>,
/// or when <see cref="OpenAsync"/> finds the opened device dead and replaces it). The open of an entry
/// runs on its own, without any caller's token: a caller that gives up only stops waiting. Whoever
/// moves an entry to Closed waits for its open to finish and then disposes the device; a device whose
/// open finishes after its entry was closed is disposed by the open itself, and that open throws
/// <see cref="ObjectDisposedException"/>. So no opened device is ever left undisposed.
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

    // Guards _entries, every Entry.State/Device and _disposeTask. Every critical section is short and
    // synchronous (no await inside), so a plain lock is enough; waiting on opens and disposing devices
    // always happens after leaving it.
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Entry> _entries = [];
    private Task? _disposeTask;

    public DeviceManager(IEnumerable<IDeviceProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToList();
        if (_providers.Select(x => x.Platform).Distinct().Count() != _providers.Count)
            throw new ArgumentException("Only one provider per platform is allowed.", nameof(providers));
    }

    public IReadOnlyList<IDeviceProvider> Providers => _providers;

    /// <summary>Devices whose open finished, that are still alive and not closed.</summary>
    public IReadOnlyList<IDevice> OpenDevices
    {
        get
        {
            lock (_sync)
            {
                return _entries.Values
                    .Where(x => x.State == EntryState.Open && x.Device!.IsAlive)
                    .Select(x => x.Device!)
                    .ToList();
            }
        }
    }

    /// <summary>Lists devices of all providers, querying providers in parallel.</summary>
    public async Task<IReadOnlyList<DeviceInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
            ThrowIfDisposed();
        IReadOnlyList<DeviceInfo>[] lists = await Task.WhenAll(_providers.Select(x => x.ListAsync(cancellationToken))).ConfigureAwait(false);
        return lists.SelectMany(x => x).ToList();
    }

    /// <summary>
    /// Opens a device, or returns the already opened instance with the same <see cref="DeviceInfo.Key"/>.
    /// Concurrent calls for the same key share one open; cancelling one caller does not cancel the open
    /// for the others. A failed open is forgotten so it can be retried. An opened device that is no
    /// longer <see cref="IDevice.IsAlive"/> is disposed and opened again.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The manager was disposed (also when it happens while the open runs).</exception>
    public async Task<IDevice> OpenAsync(DeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        IDeviceProvider provider = _providers.FirstOrDefault(x => x.Platform == info.Platform)
            ?? throw new InvalidOperationException($"No provider for platform {info.Platform}.");

        Entry entry;
        Entry? dead = null;
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_entries.TryGetValue(info.Key, out Entry? existing)
                && (existing.State == EntryState.Opening || existing.Device!.IsAlive))
            {
                entry = existing;
            }
            else
            {
                if (existing is not null)
                {
                    // Open but dead: this call takes it out and replaces it.
                    existing.State = EntryState.Closed;
                    dead = existing;
                }
                entry = new Entry(info);
                _entries[info.Key] = entry;
                // Task.Run: a provider that blocks before its first await must not run inside the lock.
                entry.OpenTask = Task.Run(() => OpenEntryAsync(provider, entry));
                // Every caller may cancel and leave: a failure nobody awaits must not surface as unobserved.
                Observe(entry.OpenTask);
            }
        }
        if (dead is not null)
        {
            // The device is gone anyway: dispose in the background so this caller is not blocked by it,
            // and a failing dispose cannot stop the reopen.
            Observe(DisposeEntryAsync(dead));
        }
        return await entry.OpenTask.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens every device in <paramref name="infos"/> in parallel.</summary>
    public async Task<IReadOnlyList<IDevice>> OpenAllAsync(IEnumerable<DeviceInfo> infos, CancellationToken cancellationToken = default)
        => await Task.WhenAll(infos.Select(x => OpenAsync(x, cancellationToken))).ConfigureAwait(false);

    /// <summary>
    /// Closes and disposes an opened device. An open still running is waited for (and its callers get
    /// <see cref="ObjectDisposedException"/>). Unknown keys are ignored.
    /// </summary>
    public async Task CloseAsync(string deviceKey)
    {
        ArgumentNullException.ThrowIfNull(deviceKey);
        Entry? entry;
        lock (_sync)
        {
            if (!_entries.Remove(deviceKey, out entry))
                return;
            entry.State = EntryState.Closed;
        }
        await DisposeEntryAsync(entry).ConfigureAwait(false);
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
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task<DeviceRunResult> RunOneAsync(
        IDevice device, Func<IDevice, CancellationToken, Task> work, SemaphoreSlim? gate, CancellationToken cancellationToken)
    {
        // Leave the caller's thread right away so a work item that blocks before its first await
        // cannot delay the other devices.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool entered = false;
        try
        {
            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                entered = true;
                stopwatch.Restart();
            }
            await work(device, cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// Closes every device, waiting for opens still running. Opens finishing later are disposed and
    /// throw <see cref="ObjectDisposedException"/>. Calling it again waits for the same work.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Task task;
        lock (_sync)
        {
            if (_disposeTask is null)
            {
                List<Entry> entries = _entries.Values.ToList();
                _entries.Clear();
                foreach (Entry entry in entries)
                    entry.State = EntryState.Closed;
                _disposeTask = DisposeEntriesAsync(entries);
            }
            task = _disposeTask;
        }
        await task.ConfigureAwait(false);
    }

    private static async Task DisposeEntriesAsync(List<Entry> entries)
    {
        // Leave the lock of DisposeAsync before awaiting anything.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        List<Exception> errors = [];
        foreach (Entry entry in entries)
        {
            try
            {
                await DisposeEntryAsync(entry).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }
        if (errors.Count > 0)
            throw new AggregateException("Some devices failed to close.", errors);
    }

    /// <summary>Runs the provider open of <paramref name="entry"/> and settles the entry state.</summary>
    private async Task<IDevice> OpenEntryAsync(IDeviceProvider provider, Entry entry)
    {
        IDevice device;
        try
        {
            device = await provider.OpenAsync(entry.Info, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            lock (_sync)
            {
                // Removed because of the open's own outcome, whatever happened to its callers.
                if (entry.State == EntryState.Opening)
                {
                    entry.State = EntryState.Faulted;
                    _entries.Remove(entry.Info.Key);
                }
            }
            throw;
        }

        lock (_sync)
        {
            if (entry.State == EntryState.Opening)
            {
                entry.State = EntryState.Open;
                entry.Device = device;
                return device;
            }
        }

        // Closed (CloseAsync or DisposeAsync) while the provider was opening: nobody else will ever
        // see this device, so it is disposed here.
        Exception? disposeError = null;
        try
        {
            await device.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            disposeError = ex;
        }
        throw new ObjectDisposedException($"Device {entry.Info.Key} was closed while it was opening.", disposeError);
    }

    /// <summary>Marks a fire-and-forget task's failure as observed.</summary>
    private static void Observe(Task task)
        => _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>Waits for the open of a closed entry and disposes its device, if the open owns one.</summary>
    private static async Task DisposeEntryAsync(Entry entry)
    {
        IDevice device;
        try
        {
            device = await entry.OpenTask.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Open failed, or saw the entry closed and disposed the device itself.
            return;
        }
        await device.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Caller holds <see cref="_sync"/>.</summary>
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposeTask is not null, this);

    private enum EntryState
    {
        Opening,
        Open,
        Faulted,
        Closed,
    }

    private sealed class Entry
    {
        public Entry(DeviceInfo info)
        {
            Info = info;
        }

        public DeviceInfo Info { get; }

        /// <summary>Guarded by <see cref="_sync"/>.</summary>
        public EntryState State { get; set; } = EntryState.Opening;

        /// <summary>Set when <see cref="State"/> becomes Open; guarded by <see cref="_sync"/>.</summary>
        public IDevice? Device { get; set; }

        /// <summary>Assigned once, under <see cref="_sync"/>, right after the entry is created.</summary>
        public Task<IDevice> OpenTask { get; set; } = null!;
    }
}
