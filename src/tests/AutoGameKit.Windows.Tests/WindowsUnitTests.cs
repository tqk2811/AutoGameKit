using System.Drawing;
using AutoGameKit.Device.Enums;
using AutoGameKit.Windows.Helpers;

namespace AutoGameKit.Windows.Tests;

public class WindowsUnitTests
{
    private static readonly Rectangle Client = new(108, 131, 400, 300);
    private static readonly Rectangle Window = new(100, 100, 416, 339);
    private static readonly Rectangle VisibleFrame = new(101, 100, 414, 338);

    [Fact]
    public void ClientOffset_ZeroWhenCaptureIsClientArea()
        => Assert.Equal(Point.Empty, CaptureGeometry.GetClientOffset(Client.Size, Client, Window, VisibleFrame));

    [Fact]
    public void ClientOffset_FromWindowRectWhenCaptureIsWholeWindow()
        => Assert.Equal(new Point(8, 31), CaptureGeometry.GetClientOffset(Window.Size, Client, Window, null));

    [Fact]
    public void ClientOffset_FromVisibleFrameWhenCaptureIsVisibleFrame()
        => Assert.Equal(new Point(7, 31), CaptureGeometry.GetClientOffset(VisibleFrame.Size, Client, Window, VisibleFrame));

    [Fact]
    public void ClientOffset_UnknownLayoutAssumesTitleBarOnTop()
        => Assert.Equal(new Point(5, 25), CaptureGeometry.GetClientOffset(new Size(410, 330), Client, Window, VisibleFrame));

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
