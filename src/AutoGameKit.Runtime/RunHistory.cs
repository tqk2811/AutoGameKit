using System.Text.Json;
using System.Text.Json.Serialization;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Runtime;

/// <summary>
/// Steps of one session, newest last, keeping only the last <see cref="Capacity"/> (a bot running for
/// days must not grow without bound). Thread-safe: the session writes, the Editor/MCP read.
/// </summary>
public sealed class RunHistory
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Queue<StepRecord> _steps;
    private readonly Lock _sync = new();
    private long _total;

    public RunHistory(int capacity = 1000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
        _steps = new Queue<StepRecord>(Math.Min(capacity, 1024));
    }

    public int Capacity { get; }

    /// <summary>Steps ever added, including the ones dropped.</summary>
    public long TotalCount
    {
        get
        {
            lock (_sync)
                return _total;
        }
    }

    public void Add(StepRecord step)
    {
        ArgumentNullException.ThrowIfNull(step);
        lock (_sync)
        {
            if (_steps.Count == Capacity)
                _steps.Dequeue();
            _steps.Enqueue(step);
            _total++;
        }
    }

    /// <summary>The kept steps, oldest first.</summary>
    public IReadOnlyList<StepRecord> Snapshot()
    {
        lock (_sync)
            return _steps.ToArray();
    }

    /// <summary>The last <paramref name="count"/> steps, oldest first.</summary>
    public IReadOnlyList<StepRecord> Recent(int count)
    {
        lock (_sync)
            return _steps.Skip(Math.Max(0, _steps.Count - count)).ToArray();
    }

    /// <summary>The kept steps as a JSON array (camelCase, null fields left out).</summary>
    public string ToJson() => JsonSerializer.Serialize(Snapshot(), _jsonOptions);

    public Task WriteJsonAsync(Stream stream, CancellationToken cancellationToken = default)
        => JsonSerializer.SerializeAsync(stream, Snapshot(), _jsonOptions, cancellationToken);
}
