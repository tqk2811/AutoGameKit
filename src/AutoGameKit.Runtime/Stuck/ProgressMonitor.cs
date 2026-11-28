using System.Numerics;

namespace AutoGameKit.Runtime.Stuck;

/// <summary>
/// Endless-loop detection of one session (Plan section 4). Used by the session thread only.
/// <list type="bullet">
/// <item>
/// Main signal: node cycles. Every counted node (not pure computation) is appended to a short sequence; a cycle of
/// L nodes repeated N times in a row ends the sequence with L*(N-1) positions equal to the one L steps earlier.
/// One counter per length L keeps that in O(<see cref="RunOptions.MaxCycleLength"/>) per step.
/// </item>
/// <item>
/// Secondary signal: the screen signature, compared by Hamming distance. A screen far from the one the cycle ran on
/// restarts the cycle counting (the loop is acting on something new); a screen far from every screen seen since the
/// last progress also restarts the no-progress timer.
/// </item>
/// <item>
/// Progress (<see cref="MarkProgress"/>: a module return, <see cref="CommandContext.ReportProgress"/>) resets everything.
/// Deliberate waits are taken out of the no-progress time and also restart the cycle counting (<see cref="ExcludeWait"/>):
/// a loop that waits on purpose (<c>find -> control.wait -> find</c> on a static screen) is polling, not an endless loop;
/// the no-progress timeout (minus the waits) and the step limits remain its safety nets.
/// </item>
/// </list>
/// </summary>
internal sealed class ProgressMonitor
{
    // Screens remembered between two progress events for the "new screen" test; the oldest is forgotten first.
    private const int MaxSeenScreens = 32;

    private readonly TimeProvider _time;
    private readonly int _maxCycleLength;
    private readonly int _sameScreenMaxBits;
    private readonly List<string> _recent = [];
    private readonly int[] _matches;
    private readonly List<ulong> _seen = [];
    private ulong? _cycleScreen;
    private DateTimeOffset _lastProgress;

    public ProgressMonitor(TimeProvider time, int maxCycleLength, int sameScreenMaxBits)
    {
        _time = time;
        _maxCycleLength = Math.Max(1, maxCycleLength);
        _sameScreenMaxBits = Math.Clamp(sameScreenMaxBits, 0, 64);
        _matches = new int[_maxCycleLength + 1];
        _lastProgress = time.GetUtcNow();
    }

    public TimeSpan SinceProgress => _time.GetUtcNow() - _lastProgress;

    /// <summary>Takes the screen of a finished step into account (null = no screen captured yet).</summary>
    public void ObserveScreen(ulong? hash)
    {
        if (hash is not ulong value)
            return;
        if (_cycleScreen is not ulong cycle || !IsSameScreen(cycle, value))
        {
            ResetCycle();
            _cycleScreen = value;
        }
        if (!_seen.Any(x => IsSameScreen(x, value)))
        {
            if (_seen.Count == MaxSeenScreens)
                _seen.RemoveAt(0);
            _seen.Add(value);
            _lastProgress = _time.GetUtcNow();
        }
    }

    /// <summary>Appends a counted node; returns the most repeated cycle now ending the sequence (0 repeats = none).</summary>
    public (int Repeats, int Length) Count(string nodeKey)
    {
        (int Repeats, int Length) best = (0, 0);
        for (int length = 1; length <= _maxCycleLength; length++)
        {
            _matches[length] = _recent.Count >= length && _recent[^length] == nodeKey ? _matches[length] + 1 : 0;
            if (_matches[length] >= length)
            {
                int repeats = 1 + _matches[length] / length;
                if (repeats > best.Repeats)
                    best = (repeats, length);
            }
        }
        _recent.Add(nodeKey);
        if (_recent.Count > _maxCycleLength)
            _recent.RemoveAt(0);
        return best;
    }

    /// <summary>Forgets the node sequence (screen changed, a node with cycle detection off ran, a stuck was handled).</summary>
    public void ResetCycle()
    {
        _recent.Clear();
        Array.Clear(_matches);
    }

    /// <summary>Starts counting afresh after a stuck was handled: cycle and timer, but the seen screens stay.</summary>
    public void Restart()
    {
        ResetCycle();
        _lastProgress = _time.GetUtcNow();
    }

    /// <summary>Real progress: everything starts afresh.</summary>
    public void MarkProgress()
    {
        Restart();
        _seen.Clear();
    }

    /// <summary>
    /// A deliberate wait: its time does not count as time without progress, and the node sequence is forgotten, so a
    /// cycle containing a wait is never counted as repeated.
    /// </summary>
    public void ExcludeWait(TimeSpan waited)
    {
        if (waited <= TimeSpan.Zero)
            return;
        ResetCycle();
        DateTimeOffset now = _time.GetUtcNow();
        _lastProgress = _lastProgress + waited > now ? now : _lastProgress + waited;
    }

    private bool IsSameScreen(ulong a, ulong b) => BitOperations.PopCount(a ^ b) <= _sameScreenMaxBits;
}
