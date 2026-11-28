namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>
/// Context of a UI thread that is blocked (like WPF in <c>OnExit</c>): posted continuations are queued and never run.
/// </summary>
internal sealed class BlockedSynchronizationContext : SynchronizationContext
{
    public int Posted;

    public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Posted);

    public override void Send(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Posted);

    /// <summary>Runs <paramref name="action"/> on a new thread whose current context is a blocked one; false = timed out (deadlock).</summary>
    public static bool RunBlocking(Action action, TimeSpan timeout)
    {
        Exception? error = null;
        Thread thread = new(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new BlockedSynchronizationContext());
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }) { IsBackground = true };
        thread.Start();
        bool ended = thread.Join(timeout);
        if (error is not null)
            throw new InvalidOperationException("The blocking call failed.", error);
        return ended;
    }
}
