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

    /// <summary>Captures the device and returns the bounding box of the red marker in device pixels.</summary>
    private static async Task<Rectangle> CaptureMarkerAsync(IDevice device)
    {
        // Graphics Capture may need a moment before its first frame.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using Frame frame = await device.CaptureAsync(Ct);
                Rectangle? box = FindColor(frame.Image, TestWindow.Marker);
                if (box is Rectangle found)
                    return found;
                if (attempt >= 20)
                    Assert.Fail($"Marker not found in {frame.Size} capture of {device.Info}.");
            }
            catch (WindowDeviceException) when (attempt < 20)
            {
            }
            await Task.Delay(100, Ct);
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
