using System.Drawing;
using AutoGameKit.Core.Extensions;
using AutoGameKit.Core.Models;
using AutoGameKit.Device;
using AutoGameKit.Device.Enums;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Device.Models;
using AutoGameKit.Windows.Enums;
using AutoGameKit.Windows.Models;
using AutoGameKit.Windows.Tests.TestWindows;

namespace AutoGameKit.Windows.Tests;

/// <summary>
/// Drives real windows (WinForms forms created by the test) through <see cref="WindowDevice"/>.
/// Needs an interactive desktop session; windows are shown without taking focus.
/// </summary>
[Trait("Category", "Integration")]
public class WindowDeviceIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<WindowCaptureMode> CaptureModes => [WindowCaptureMode.PrintWindow, WindowCaptureMode.GraphicsCapture];

    [Theory]
    [MemberData(nameof(CaptureModes))]
    public async Task CaptureThenTapMarker_ClickLandsOnMarkerInClientCoordinates(WindowCaptureMode mode)
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        WindowDeviceProvider provider = new(new WindowDeviceOptions { CaptureMode = mode });
        await using IDevice device = await provider.OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Rectangle marker = await CaptureMarkerAsync(device);
        Assert.Equal(TestWindow.MarkerBounds.Size, marker.Size);

        await device.TapAsync(marker.Center(), Ct);

        Point expected = TestWindow.MarkerBounds.Center();
        await window.WaitEventAsync(e => e == $"down {expected.X},{expected.Y}", Ct);
        await window.WaitEventAsync(e => e == $"up {expected.X},{expected.Y}", Ct);
    }

    [Fact]
    public async Task ManyWindows_CaptureAndTapInParallel()
    {
        const int count = 3;
        Color[] colors = [Color.FromArgb(0, 0, 255), Color.FromArgb(0, 128, 0), Color.FromArgb(128, 0, 128)];
        TestWindow[] windows = await Task.WhenAll(Enumerable.Range(0, count)
            .Select(i => TestWindow.StartAsync($"agk-par{i}-{Guid.NewGuid():N}", colors[i])));
        try
        {
            await using DeviceManager manager = new([new WindowDeviceProvider()]);
            IReadOnlyList<IDevice> devices = await manager.OpenAllAsync(
                windows.Select(w => WindowDeviceProvider.Describe(w.Handle)), Ct);

            IReadOnlyList<DeviceRunResult> results = await manager.RunOnEachAsync(devices, async (device, ct) =>
            {
                Rectangle marker = await CaptureMarkerAsync(device);
                await device.TapAsync(marker.Center(), ct);
            }, cancellationToken: Ct);

            Assert.All(results, r => Assert.True(r.Succeeded, $"{r.Device.Info}: {r.Error}"));
            Point expected = TestWindow.MarkerBounds.Center();
            foreach (TestWindow window in windows)
                await window.WaitEventAsync(e => e == $"down {expected.X},{expected.Y}", Ct);
        }
        finally
        {
            foreach (TestWindow window in windows)
                window.Dispose();
        }
    }

    [Fact]
    public async Task Capture_FrameSizeMatchesScreenSize()
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 128, 0));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Size size = await device.GetScreenSizeAsync(Ct);
        using Frame frame = await device.CaptureAsync(Ct);

        Assert.Equal(size, frame.Size);
        Assert.True(frame.Size.Width >= TestWindow.ClientSize.Width && frame.Size.Height >= TestWindow.ClientSize.Height,
            $"frame {frame.Size} smaller than client {TestWindow.ClientSize}");
    }

    [Fact]
    public async Task Swipe_PressesAtStartAndReleasesAtEnd()
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);
        Rectangle marker = await CaptureMarkerAsync(device);
        // Device point of client (0,0): the marker's device position minus its client position.
        Point origin = new(marker.X - TestWindow.MarkerBounds.X, marker.Y - TestWindow.MarkerBounds.Y);

        await device.SwipeAsync(new Point(origin.X + 20, origin.Y + 30), new Point(origin.X + 300, origin.Y + 200),
            TimeSpan.FromMilliseconds(100), Ct);

        await window.WaitEventAsync(e => e == "down 20,30", Ct);
        await window.WaitEventAsync(e => e == "up 300,200", Ct);
    }

    [Fact]
    public async Task KeyAndText_ReachTheWindow()
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        await device.KeyAsync(DeviceKey.Up, Ct);
        await device.InputTextAsync("Aé", Ct);

        await window.WaitEventAsync(e => e == "keydown Up", Ct);
        await window.WaitEventAsync(e => e == "char 0041", Ct);
        await window.WaitEventAsync(e => e == "char 00E9", Ct);
    }

    [Fact]
    public async Task KeyAsync_AndroidOnlyKeyThrowsNotSupported()
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        await Assert.ThrowsAsync<NotSupportedException>(() => device.KeyAsync(DeviceKey.Back, Ct));
    }

    [Fact]
    public async Task ListAsync_FindsWindowByTitle()
    {
        string title = $"agk-list-{Guid.NewGuid():N}";
        using TestWindow window = await TestWindow.StartAsync(title, Color.FromArgb(0, 0, 255));

        IReadOnlyList<DeviceInfo> list = await new WindowDeviceProvider(new WindowDeviceOptions { TitleContains = title }).ListAsync(Ct);

        DeviceInfo info = Assert.Single(list);
        Assert.Equal(title, info.Name);
        Assert.Equal(WindowDeviceProvider.FormatHandle(window.Handle), info.Id);
    }

    [Theory]
    [MemberData(nameof(CaptureModes))]
    public async Task DpiUnawareWindow_TapOnCapturedMarker_LandsOnMarkerInLogicalCoordinates(WindowCaptureMode mode)
    {
        // Meaningful on displays above 100% scaling: the window is then DPI virtualized, its client
        // coordinates are logical while Graphics Capture (and GetWindowRect here) are physical.
        using TestWindow window = await TestWindow.StartAsync($"agk-unaware-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255), dpiUnaware: true);
        await using IDevice device = await new WindowDeviceProvider(new WindowDeviceOptions { CaptureMode = mode })
            .OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Rectangle marker = await CaptureMarkerAsync(device);
        await device.TapAsync(marker.Center(), Ct);

        Point expected = TestWindow.MarkerBounds.Center();
        string down = await window.WaitEventAsync(e => e.StartsWith("down ", StringComparison.Ordinal), Ct);
        string[] xy = down["down ".Length..].Split(',');
        // One logical pixel of tolerance: a physical pixel may round to either neighbour.
        Assert.InRange(int.Parse(xy[0]), expected.X - 1, expected.X + 1);
        Assert.InRange(int.Parse(xy[1]), expected.Y - 1, expected.Y + 1);
    }

    [Theory]
    [MemberData(nameof(CaptureModes))]
    public async Task ChildTarget_FramesAreChildAreaAndTapGoesToChild(WindowCaptureMode mode)
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-child-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255), withChild: true);
        WindowDeviceOptions options = new()
        {
            CaptureMode = mode,
            Child = new WindowChildSelector { TitleContains = TestWindow.ChildTitle },
        };
        await using IDevice device = await new WindowDeviceProvider(options).OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Size size = await device.GetScreenSizeAsync(Ct);
        using (Frame frame = await CaptureWithRetryAsync(device))
        {
            Assert.Equal(TestWindow.ChildBounds.Size, frame.Size);
            Assert.Equal(size, frame.Size);
            // The red marker of the parent lies outside the child: a cropped frame must not contain it.
            Assert.Null(FindColor(frame.Image, TestWindow.Marker));
        }

        await device.TapAsync(new Point(10, 20), Ct);

        await window.WaitEventAsync(e => e == "child down 10,20", Ct);
        await window.WaitEventAsync(e => e == "child up 10,20", Ct);
    }

    [Fact]
    public async Task LongPress_WindowClosedWhileHolding_KeepsOriginalCancellation()
    {
        TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);
        using CancellationTokenSource cts = new();

        Task press = device.LongPressAsync(new Point(50, 50), TimeSpan.FromMinutes(5), cts.Token);
        await window.WaitEventAsync(e => e.StartsWith("down ", StringComparison.Ordinal), Ct);
        window.Dispose();
        await WaitUntilAsync(() => !device.IsAlive, "the window to close");
        cts.Cancel();

        // The button release in finally fails on the closed window; it must not replace the cancellation.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => press);
    }

    [Fact]
    public async Task DisposeAsync_WhilePressRuns_CancelsItAndLaterCallsThrowObjectDisposed()
    {
        using TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Task press = device.LongPressAsync(new Point(50, 50), TimeSpan.FromMinutes(5), Ct);
        await window.WaitEventAsync(e => e.StartsWith("down ", StringComparison.Ordinal), Ct);
        await device.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => press);
        await window.WaitEventAsync(e => e.StartsWith("up ", StringComparison.Ordinal), Ct);
        Assert.False(device.IsAlive);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => device.CaptureAsync(Ct));
    }

    [Fact]
    public async Task Disconnected_RaisedWhenWindowCloses()
    {
        TestWindow window = await TestWindow.StartAsync($"agk-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider().OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);
        int raised = 0;
        device.Disconnected += (_, _) => Interlocked.Increment(ref raised);

        window.Dispose();
        await WaitUntilAsync(() => !device.IsAlive, "the window to close");
        await Assert.ThrowsAsync<WindowDeviceException>(() => device.TapAsync(Point.Empty, Ct));
        await Assert.ThrowsAsync<WindowDeviceException>(() => device.TapAsync(Point.Empty, Ct));

        // Raised on the thread pool, so it may land a moment after the failing call.
        await WaitUntilAsync(() => Volatile.Read(ref raised) > 0, "the Disconnected event");
        await Task.Delay(100, Ct);
        Assert.Equal(1, Volatile.Read(ref raised));
    }

    /// <summary>
    /// SendInput moves the real cursor and activates the window: opt in with
    /// <c>AUTOGAMEKIT_SENDINPUT=1</c> (do not touch the mouse while it runs).
    /// </summary>
    [Fact]
    public async Task SendInput_TapLandsOnMarker()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("AUTOGAMEKIT_SENDINPUT") == "1", "Set AUTOGAMEKIT_SENDINPUT=1 to run (moves the real mouse).");
        using TestWindow window = await TestWindow.StartAsync($"agk-send-{Guid.NewGuid():N}", Color.FromArgb(0, 0, 255));
        await using IDevice device = await new WindowDeviceProvider(new WindowDeviceOptions { InputMode = WindowInputMode.SendInput })
            .OpenAsync(WindowDeviceProvider.Describe(window.Handle), Ct);

        Rectangle marker = await CaptureMarkerAsync(device);
        await device.TapAsync(marker.Center(), Ct);

        Point expected = TestWindow.MarkerBounds.Center();
        await window.WaitEventAsync(e => e == $"down {expected.X},{expected.Y}", Ct);
    }

    private static async Task<Frame> CaptureWithRetryAsync(IDevice device)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            try
            {
                Frame frame = await device.CaptureAsync(Ct);
                // Graphics Capture: the first frames may predate the layout; wait for the child color.
                if (FindColor(frame.Image, Color.FromArgb(0, 200, 200)) is not null || DateTime.UtcNow >= deadline)
                    return frame;
                frame.Dispose();
            }
            catch (WindowDeviceException) when (DateTime.UtcNow < deadline)
            {
            }
            await Task.Yield();
        }
    }

    /// <summary>Captures the device and returns the bounding box of the red marker in device pixels.</summary>
    private static async Task<Rectangle> CaptureMarkerAsync(IDevice device)
    {
        // Graphics Capture may need a moment before its first frame: poll until a deadline.
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            string state;
            try
            {
                using Frame frame = await device.CaptureAsync(Ct);
                if (FindColor(frame.Image, TestWindow.Marker) is Rectangle found)
                    return found;
                state = $"marker not found in {frame.Size} capture";
            }
            catch (WindowDeviceException ex)
            {
                state = ex.Message;
            }
            if (DateTime.UtcNow >= deadline)
                Assert.Fail($"{device.Info}: {state}");
            await Task.Yield();
        }
    }

    /// <summary>Polls until <paramref name="condition"/> holds or the deadline passes.</summary>
    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                Assert.Fail($"Timed out waiting for {what}.");
            await Task.Yield();
        }
    }

    private static Rectangle? FindColor(Bitmap bitmap, Color color)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                Color c = bitmap.GetPixel(x, y);
                if (c.R == color.R && c.G == color.G && c.B == color.B)
                {
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }
        }
        return maxX < 0 ? null : Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
    }
}
