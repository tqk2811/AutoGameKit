using Microsoft.Extensions.Time.Testing;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that tells when a timer is created: a test can wait until a delay is really
/// pending (e.g. inside <c>control.wait</c>) before advancing the clock past it, without real sleeps.
/// </summary>
public sealed class SignalingTimeProvider : TimeProvider
{
    private readonly TaskCompletionSource _timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeTimeProvider Fake { get; } = new();

    /// <summary>Completes when the first timer is created.</summary>
    public Task TimerCreated => _timerCreated.Task;

    public override DateTimeOffset GetUtcNow() => Fake.GetUtcNow();

    public override long GetTimestamp() => Fake.GetTimestamp();

    public override long TimestampFrequency => Fake.TimestampFrequency;

    public override TimeZoneInfo LocalTimeZone => Fake.LocalTimeZone;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = Fake.CreateTimer(callback, state, dueTime, period);
        _timerCreated.TrySetResult();
        return timer;
    }
}
