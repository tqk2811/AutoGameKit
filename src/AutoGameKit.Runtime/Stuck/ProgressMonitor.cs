namespace AutoGameKit.Runtime.Stuck;

/// <summary>
/// Endless-loop detection of one session (Plan section 4). Progress is: the screen signature changed,
/// a module returned, or a command reported progress (<see cref="CommandContext.ReportProgress"/>, e.g. a
/// counted loop advancing). Between two progress events it counts runs per node; a node running more than
/// the limit, or no progress for longer than the timeout, is stuck.
/// </summary>
internal sealed class ProgressMonitor
{
    private readonly Dictionary<string, int> _runs = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private ulong? _lastHash;
    private DateTimeOffset _lastProgress;

    public ProgressMonitor(TimeProvider time)
    {
        _time = time;
        _lastProgress = time.GetUtcNow();
    }

    /// <summary>Records a finished step; returns how many times this node ran since the last progress.</summary>
    public int Observe(string nodeKey, ulong? screenHash)
    {
        if (screenHash != _lastHash)
        {
            _lastHash = screenHash;
            MarkProgress();
        }
        int runs = _runs.TryGetValue(nodeKey, out int count) ? count + 1 : 1;
        _runs[nodeKey] = runs;
        return runs;
    }

    public void MarkProgress()
    {
        _runs.Clear();
        _lastProgress = _time.GetUtcNow();
    }

    public TimeSpan SinceProgress => _time.GetUtcNow() - _lastProgress;
}
