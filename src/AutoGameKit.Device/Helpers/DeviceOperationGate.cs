namespace AutoGameKit.Device.Helpers;

/// <summary>
/// Lets a device dispose safely while operations run. Each public operation of the device runs inside
/// <see cref="Enter"/>; <see cref="CloseAsync"/> (called first thing in the device's dispose) marks the
/// device closed under the lock, so no new operation starts (they throw
/// <see cref="ObjectDisposedException"/>), cancels <see cref="Operation.Token"/> of those still running,
/// and waits until all of them left. Only then does the device free its resources, so nothing is
/// disposed while somebody still uses it.
/// </summary>
public sealed class DeviceOperationGate
{
    private readonly object _owner;
    private readonly Lock _sync = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _active;
    private bool _closed;

    /// <param name="owner">The device, named in <see cref="ObjectDisposedException"/>.</param>
    public DeviceOperationGate(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
    }

    /// <summary>True once <see cref="CloseAsync"/> was called.</summary>
    public bool IsClosed
    {
        get
        {
            lock (_sync)
                return _closed;
        }
    }

    /// <summary>
    /// Starts an operation. Dispose the result when the operation ends (use <c>using</c>).
    /// </summary>
    /// <param name="cancellationToken">Caller's token; linked into <see cref="Operation.Token"/>.</param>
    /// <exception cref="ObjectDisposedException">The gate is closed.</exception>
    public Operation Enter(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_closed, _owner);
            _active++;
        }
        try
        {
            return new Operation(this, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token));
        }
        catch
        {
            Exit();
            throw;
        }
    }

    /// <summary>
    /// Closes the gate, cancels running operations and completes when the last one has left.
    /// Every call returns the same wait.
    /// </summary>
    public async Task CloseAsync()
    {
        bool first;
        lock (_sync)
        {
            first = !_closed;
            _closed = true;
            if (_active == 0)
                _drained.TrySetResult();
        }
        if (first)
        {
            _closing.Cancel();
            await _drained.Task;
            // No operation is left and none can start: the source is not used any more.
            _closing.Dispose();
            return;
        }
        await _drained.Task;
    }

    private void Exit()
    {
        lock (_sync)
        {
            _active--;
            if (_closed && _active == 0)
                _drained.TrySetResult();
        }
    }

    /// <summary>One running operation; dispose it when the operation ends.</summary>
    public sealed class Operation : IDisposable
    {
        private DeviceOperationGate? _gate;
        private readonly CancellationTokenSource _token;

        internal Operation(DeviceOperationGate gate, CancellationTokenSource token)
        {
            _gate = gate;
            _token = token;
        }

        /// <summary>Cancelled when the caller's token is, or when the device is being disposed.</summary>
        public CancellationToken Token => _token.Token;

        public void Dispose()
        {
            DeviceOperationGate? gate = Interlocked.Exchange(ref _gate, null);
            if (gate is null)
                return;
            _token.Dispose();
            gate.Exit();
        }
    }
}
