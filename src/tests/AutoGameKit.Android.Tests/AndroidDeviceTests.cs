using System.Drawing;
using AutoGameKit.Android.Tests.Fakes;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Models;

namespace AutoGameKit.Android.Tests;

public class AndroidDeviceTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AndroidDevice CreateDevice(FakeAndroidChannel channel)
    {
        DeviceInfo info = new() { Id = "fake", Name = "Fake", Platform = DevicePlatform.Android };
        // The runner is never used while the channel knows the screen size; adb is not started.
        AdbCommandRunner runner = new(new AdbClient("adb.exe", TimeSpan.FromSeconds(5)), info.Id);
        return new AndroidDevice(info, runner, channel);
    }

    [Fact]
    public async Task Coordinates_FrameSizeEqualsScreenSizeAndInputIsPassedUnchanged_AlsoAfterRotation()
    {
        FakeAndroidChannel channel = new(new Size(1080, 2400));
        await using AndroidDevice device = CreateDevice(channel);

        foreach (Size size in new[] { new Size(1080, 2400), new Size(2400, 1080) })
        {
            channel.Size = size;
            Size screen = await device.GetScreenSizeAsync(Ct);
            using Frame frame = await device.CaptureAsync(Ct);
            Assert.Equal(screen, frame.Size);

            Point corner = new(frame.Size.Width - 1, frame.Size.Height - 1);
            await device.TapAsync(corner, Ct);
            Assert.Equal($"tap {corner.X},{corner.Y}", channel.Actions.Last());
        }
    }

    [Fact]
    public async Task DisposeAsync_SecondCallWaitsUntilChannelIsDisposed()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAndroidChannel channel = new(new Size(10, 10)) { DisposeGate = gate.Task };
        AndroidDevice device = CreateDevice(channel);

        Task first = device.DisposeAsync().AsTask();
        await channel.DisposeStarted.Task.WaitAsync(Guard, Ct);
        Task second = device.DisposeAsync().AsTask();

        await Task.Delay(200, Ct);
        Assert.False(second.IsCompleted);
        Assert.False(channel.IsDisposed);
        gate.SetResult();
        await second.WaitAsync(Guard, Ct);
        await first.WaitAsync(Guard, Ct);
        Assert.True(channel.IsDisposed);
    }

    [Fact]
    public async Task DisposeAsync_WaitsForRunningCaptureBeforeDisposingChannel()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeAndroidChannel channel = new(new Size(10, 10)) { CaptureGate = gate.Task };
        AndroidDevice device = CreateDevice(channel);

        Task<Frame> capture = device.CaptureAsync(Ct);
        await channel.CaptureStarted.Task.WaitAsync(Guard, Ct);
        Task dispose = device.DisposeAsync().AsTask();

        // Dispose cancels the running capture, and disposes the channel only after it returned.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => capture);
        await dispose.WaitAsync(Guard, Ct);
        Assert.True(channel.IsDisposed);
        Assert.False(device.IsAlive);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => device.TapAsync(Point.Empty, Ct));
    }

    [Fact]
    public async Task ChannelDisconnect_MarksDeviceDeadAndRaisesDisconnectedOnce()
    {
        FakeAndroidChannel channel = new(new Size(10, 10));
        await using AndroidDevice device = CreateDevice(channel);
        int raised = 0;
        TaskCompletionSource firstRaise = new(TaskCreationOptions.RunContinuationsAsynchronously);
        device.Disconnected += (_, _) =>
        {
            Interlocked.Increment(ref raised);
            firstRaise.TrySetResult();
        };

        channel.Disconnect();
        channel.Disconnect();

        Assert.False(device.IsAlive);
        // Disconnected is raised on the thread pool, so wait for it before counting.
        await firstRaise.Task.WaitAsync(Guard, Ct);
        await Task.Delay(200, Ct); // give a (wrong) second raise time to show up
        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData("com.x;reboot")]
    [InlineData("com.x$y")]
    [InlineData("com x")]
    public async Task AppMethods_RejectNamesThatAreNotInertForSh(string name)
    {
        await using AndroidDevice device = CreateDevice(new FakeAndroidChannel(new Size(10, 10)));

        await Assert.ThrowsAsync<ArgumentException>(() => device.IsAppRunningAsync(name, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => device.StartAppAsync(name, cancellationToken: Ct));
    }
}
