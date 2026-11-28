using System.Drawing;
using System.Reflection;
using AutoGameKit.Android.Channels;
using TqkLibrary.Scrcpy.Enums;
using TqkLibrary.Scrcpy.Interfaces;

namespace AutoGameKit.Android.Tests;

public class ScrcpyInputTests
{
    private static readonly Size Screen = new(1080, 2400);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tap_SendsDownThenUpAtThePoint()
    {
        RecordingControl control = RecordingControl.Create();
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);

        await input.TapAsync(new Point(10, 20), Ct);

        Assert.Equal(["ACTION_DOWN 10,20", "ACTION_UP 10,20"], control.Events);
    }

    [Fact]
    public async Task Press_CancelledWhileHeld_StillSendsUp()
    {
        RecordingControl control = RecordingControl.Create();
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task press = input.PressAsync(new Point(5, 6), TimeSpan.FromMinutes(1), cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => press);
        Assert.Equal(["ACTION_DOWN 5,6", "ACTION_UP 5,6"], control.Events);
    }

    [Fact]
    public async Task Swipe_CancelledMidway_SendsUpAtTheLastPosition()
    {
        RecordingControl control = RecordingControl.Create();
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        control.OnTouch = e => { if (e.StartsWith("ACTION_MOVE")) cts.Cancel(); };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => input.SwipeAsync(new Point(0, 0), new Point(1000, 0), TimeSpan.FromSeconds(10), cts.Token));

        Assert.Equal("ACTION_DOWN 0,0", control.Events[0]);
        Assert.Equal(control.Events[^2].Replace("ACTION_MOVE", "ACTION_UP"), control.Events[^1]);
    }

    [Fact]
    public async Task Swipe_Completes_EndsWithUpAtTarget()
    {
        RecordingControl control = RecordingControl.Create();
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);

        await input.SwipeAsync(new Point(0, 0), new Point(100, 50), TimeSpan.FromMilliseconds(30), Ct);

        Assert.Equal("ACTION_DOWN 0,0", control.Events[0]);
        Assert.Equal("ACTION_MOVE 100,50", control.Events[^2]);
        Assert.Equal("ACTION_UP 100,50", control.Events[^1]);
    }

    [Fact]
    public async Task Key_CancelledWhileHeld_StillSendsUp()
    {
        RecordingControl control = RecordingControl.Create();
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        control.OnKey = _ => cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => input.KeyAsync(4, cts.Token));

        Assert.Equal(["key ACTION_DOWN 4", "key ACTION_UP 4"], control.Events);
    }

    [Fact]
    public async Task UpFailureAfterCancel_DoesNotHideTheCancellation()
    {
        RecordingControl control = RecordingControl.Create();
        control.FailUp = true;
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task press = input.PressAsync(Point.Empty, TimeSpan.FromMinutes(1), cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => press);
    }

    [Fact]
    public async Task UpFailureAfterSuccess_Throws()
    {
        RecordingControl control = RecordingControl.Create();
        control.FailUp = true;
        ScrcpyInput input = new(control.AsControl(), "fake", () => Screen);

        await Assert.ThrowsAsync<AndroidDeviceException>(() => input.TapAsync(Point.Empty, Ct));
    }

    /// <summary>IControl fake built with DispatchProxy: only the inject methods are used by ScrcpyInput.</summary>
    public class RecordingControl : DispatchProxy
    {
        private readonly List<string> _events = [];

        public IReadOnlyList<string> Events { get { lock (_events) return _events.ToArray(); } }
        public Action<string>? OnTouch { get; set; }
        public Action<string>? OnKey { get; set; }
        public bool FailUp { get; set; }

        public static RecordingControl Create() => (RecordingControl)(object)Create<IControl, RecordingControl>();

        public IControl AsControl() => (IControl)(object)this;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IControl.InjectTouchEvent):
                {
                    AndroidMotionEventAction action = (AndroidMotionEventAction)args![0]!;
                    Rectangle position = (Rectangle)args[2]!;
                    string e = $"{action} {position.X},{position.Y}";
                    lock (_events) _events.Add(e);
                    OnTouch?.Invoke(e);
                    return !(FailUp && action == AndroidMotionEventAction.ACTION_UP);
                }
                case nameof(IControl.InjectKeycode):
                {
                    AndroidKeyEventAction action = (AndroidKeyEventAction)args![0]!;
                    string e = $"key {action} {(int)(AndroidKeyCode)args[1]!}";
                    lock (_events) _events.Add(e);
                    OnKey?.Invoke(e);
                    return !(FailUp && action == AndroidKeyEventAction.ACTION_UP);
                }
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
