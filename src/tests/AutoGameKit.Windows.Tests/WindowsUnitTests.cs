using System.Drawing;
using AutoGameKit.Device.Enums;
using AutoGameKit.Windows.Helpers;
using AutoGameKit.Windows.Inputs;
using AutoGameKit.Windows.Models;

namespace AutoGameKit.Windows.Tests;

public class WindowsUnitTests
{
    private static readonly Rectangle Client = new(108, 131, 400, 300);
    private static readonly Rectangle Window = new(100, 100, 416, 339);
    private static readonly Rectangle VisibleFrame = new(101, 100, 414, 338);

    private static CaptureMapping MapTopLevel(Size captureSize, Rectangle? visibleFrame)
        => CaptureGeometry.Map(captureSize, Client, Window, visibleFrame, Client, Client.Size, cropToTarget: false);

    [Fact]
    public void Map_CaptureIsClientArea_Identity()
    {
        CaptureMapping mapping = MapTopLevel(Client.Size, VisibleFrame);

        Assert.Equal(Client.Size, mapping.FrameSize);
        Assert.Equal(new Point(0, 0), mapping.ToClient(new Point(0, 0)));
        Assert.Equal(new Point(399, 299), mapping.ToClient(new Point(399, 299)));
    }

    [Fact]
    public void Map_CaptureIsWholeWindow_ShiftsByFrame()
        => Assert.Equal(new Point(0, 0), MapTopLevel(Window.Size, null).ToClient(new Point(8, 31)));

    [Fact]
    public void Map_CaptureIsVisibleFrame_ShiftsByVisibleFrame()
        => Assert.Equal(new Point(0, 0), MapTopLevel(VisibleFrame.Size, VisibleFrame).ToClient(new Point(7, 31)));

    [Fact]
    public void Map_UnknownLayout_AssumesTitleBarOnTop()
        => Assert.Equal(new Point(0, 0), MapTopLevel(new Size(410, 330), VisibleFrame).ToClient(new Point(5, 25)));

    /// <summary>
    /// DPI-unaware window at 150%: rects are physical (window 624x509, client 600x450) but mouse
    /// messages use the logical client (400x300). Graphics Capture returns physical pixels.
    /// </summary>
    [Fact]
    public void Map_PhysicalCaptureOfVirtualizedWindow_ScalesToLogicalClient()
    {
        Rectangle client = new(162, 196, 600, 450);
        Rectangle window = new(150, 150, 624, 509);
        CaptureMapping mapping = CaptureGeometry.Map(window.Size, client, window, null, client, new Size(400, 300), cropToTarget: false);

        // Physical pixel (12 + 195, 46 + 105) is logical (130, 70): the marker center of the test window.
        Assert.Equal(new Point(130, 70), mapping.ToClient(new Point(12 + 195, 46 + 105)));
        Assert.Equal(new Point(0, 0), mapping.ToClient(new Point(12, 46)));
    }

    /// <summary>GDI capture of the same window is in logical pixels: the capture is the window scaled by 2/3.</summary>
    [Fact]
    public void Map_LogicalCaptureOfVirtualizedWindow_ScalesOffsetIntoCapture()
    {
        Rectangle client = new(162, 196, 600, 450);
        Rectangle window = new(150, 150, 624, 510);
        CaptureMapping mapping = CaptureGeometry.Map(new Size(416, 340), client, window, null, client, new Size(400, 300), cropToTarget: false);

        Assert.Equal(new Size(416, 340), mapping.FrameSize);
        Assert.Equal(new Point(130, 70), mapping.ToClient(new Point(8 + 130, 31 + 70)));
    }

    [Fact]
    public void Map_ChildTarget_CropsFrameToChildAndMapsIntoChildClient()
    {
        Rectangle child = new(Client.X + 200, Client.Y + 120, 160, 100);
        CaptureMapping mapping = CaptureGeometry.Map(Window.Size, Client, Window, null, child, child.Size, cropToTarget: true);

        Assert.Equal(new Rectangle(8 + 200, 31 + 120, 160, 100), mapping.Region);
        Assert.Equal(new Point(10, 20), mapping.ToClient(new Point(10, 20)));
    }

    [Fact]
    public void Map_NoCaptureYet_UsesTargetClientSize()
        => Assert.Equal(Client.Size, MapTopLevel(Size.Empty, VisibleFrame).FrameSize);

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(4479, 1599, 65535, 65535)]
    [InlineData(-1920, 0, 0, 0)]
    public void SendInput_ToAbsolute_NormalizesOverVirtualDesktop(int x, int y, int expectedX, int expectedY)
    {
        // Two monitors: 1920x1080 on the left (negative x) and 2560x1600 primary.
        Rectangle virtualScreen = x < 0 ? new Rectangle(-1920, 0, 4480, 1600) : new Rectangle(0, 0, 4480, 1600);

        Assert.Equal(new Point(expectedX, expectedY), SendInputSender.ToAbsolute(new Point(x, y), virtualScreen));
    }

    [Fact]
    public void WindowsKeys_AndroidOnlyKeysThrow()
    {
        DeviceKey[] androidOnly = [DeviceKey.Back, DeviceKey.AppHome, DeviceKey.AppSwitch, DeviceKey.Power];
        foreach (DeviceKey key in Enum.GetValues<DeviceKey>())
        {
            if (androidOnly.Contains(key))
                Assert.Throws<NotSupportedException>(() => WindowsKeyCodes.Get(key));
            else
                Assert.True(WindowsKeyCodes.Get(key).Code > 0, $"{key} has no virtual key");
        }
    }

    [Theory]
    [InlineData("0x1A2B", 0x1A2B)]
    [InlineData("1a2b", 0x1A2B)]
    public void ParseHandle_AcceptsHex(string id, long expected)
        => Assert.Equal((nint)expected, WindowDeviceProvider.ParseHandle(id));

    [Theory]
    [InlineData("")]
    [InlineData("0x0")]
    [InlineData("zz")]
    public void ParseHandle_RejectsInvalid(string id)
        => Assert.Throws<ArgumentException>(() => WindowDeviceProvider.ParseHandle(id));

    [Fact]
    public void FormatHandle_RoundTrips()
        => Assert.Equal((nint)0xABCDEF, WindowDeviceProvider.ParseHandle(WindowDeviceProvider.FormatHandle(0xABCDEF)));
}
