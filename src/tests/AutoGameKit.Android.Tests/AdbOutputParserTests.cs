using System.Drawing;
using AutoGameKit.Android.Helpers;

namespace AutoGameKit.Android.Tests;

public class AdbOutputParserTests
{
    [Fact]
    public void ParseWmSize_PhysicalOnly()
        => Assert.Equal(new Size(1080, 2400), AdbOutputParser.ParseWmSize("Physical size: 1080x2400\r\n"));

    [Fact]
    public void ParseWmSize_OverrideWins()
        => Assert.Equal(new Size(720, 1600),
            AdbOutputParser.ParseWmSize("Physical size: 1080x2400\nOverride size: 720x1600\n"));

    [Fact]
    public void ParseWmSize_GarbageReturnsNull()
        => Assert.Null(AdbOutputParser.ParseWmSize("error: device offline"));

    // Android 10+ "dumpsys display": a secondary (external) display rotated differently comes first.
    private const string MultiDisplayViewports = """
        DISPLAY MANAGER (dumpsys display)
          mViewports=[DisplayViewport{type=EXTERNAL, valid=true, isActive=true, displayId=2, uniqueId='local:1', physicalPort=1, orientation=0, logicalFrame=Rect(0, 0 - 1920, 1080), physicalFrame=Rect(0, 0 - 1920, 1080), deviceWidth=1920, deviceHeight=1080}, DisplayViewport{type=VIRTUAL, valid=true, isActive=true, displayId=0, uniqueId='virtual:x', physicalPort=null, orientation=3, logicalFrame=Rect(0, 0 - 10, 10), physicalFrame=Rect(0, 0 - 10, 10), deviceWidth=10, deviceHeight=10}, DisplayViewport{type=INTERNAL, valid=true, isActive=true, displayId=0, uniqueId='local:0', physicalPort=0, orientation=1, logicalFrame=Rect(0, 0 - 2400, 1080), physicalFrame=Rect(0, 0 - 2400, 1080), deviceWidth=2400, deviceHeight=1080}]
        Logical Displays: size=2
          Display 2:
            mOverrideDisplayInfo=DisplayInfo{"HDMI", displayId 2, real 1920 x 1080, rotation 0, state ON}
          Display 0:
            mOverrideDisplayInfo=DisplayInfo{"Built-in Screen", displayId 0, deviceProductInfo DeviceProductInfo{name=x}, real 2400 x 1080, rotation 1, state ON}
        """;

    // Android 8/9: default viewport plus an invalid external placeholder that also says displayId=0.
    private const string LegacyViewports = """
          mDefaultViewport=DisplayViewport{valid=true, displayId=0, uniqueId='local:0', orientation=3, logicalFrame=Rect(0, 0 - 1920, 1080), deviceWidth=1920, deviceHeight=1080}
          mExternalTouchViewport=DisplayViewport{valid=false, displayId=0, uniqueId='null', orientation=0, logicalFrame=Rect(0, 0 - 0, 0), deviceWidth=0, deviceHeight=0}
        """;

    // Viewports missing (emulator images): only the logical display info is there.
    private const string DisplayInfoOnly = """
          Display 1:
            mOverrideDisplayInfo=DisplayInfo{"Overlay", displayId 1, real 720 x 480, rotation 0, state ON}
          Display 0:
            mOverrideDisplayInfo=DisplayInfo{"Built-in Screen", displayId 0, deviceProductInfo DeviceProductInfo{name=x}, real 1080 x 1920, rotation 2, state ON}
        """;

    [Theory]
    [InlineData(MultiDisplayViewports, 1)]
    [InlineData(LegacyViewports, 3)]
    [InlineData(DisplayInfoOnly, 2)]
    public void ParseDisplayOrientation_UsesDefaultDisplay(string output, int expected)
        => Assert.Equal(expected, AdbOutputParser.ParseDisplayOrientation(output));

    [Fact]
    public void ParseDisplayOrientation_NothingKnownReturnsNull()
        => Assert.Null(AdbOutputParser.ParseDisplayOrientation("Can't find service: display"));

    [Fact]
    public void ParseOnlineDevices_KeepsOnlyDeviceState()
        => Assert.Equal(["emulator-5554", "R58M123"], AdbOutputParser.ParseOnlineDevices(
            "* daemon not running; starting now at tcp:5037\r\n* daemon started successfully\r\nList of devices attached\r\n"
            + "emulator-5554\tdevice\r\nR58M123\tdevice product:a model:b\r\nZY22\toffline\r\nQ1\tunauthorized\r\n\r\n"));

    [Theory]
    [InlineData("  mResumedActivity: ActivityRecord{1a2b3c u0 com.example.game/.MainActivity t12}", "com.example.game")]
    [InlineData("    topResumedActivity=ActivityRecord{9f u0 com.android.launcher3/.uioverrides.QuickstepLauncher t5}", "com.android.launcher3")]
    [InlineData("  ResumedActivity: ActivityRecord{77 u10 org.x_y.app/org.x_y.app.Main t3}", "org.x_y.app")]
    [InlineData("  mResumedActivity: null", null)]
    public void ParseResumedPackage_ReadsForegroundPackage(string output, string? expected)
        => Assert.Equal(expected, AdbOutputParser.ParseResumedPackage(output));

    [Theory]
    [InlineData("12345\n", true)]
    [InlineData("123 456\n", true)]
    [InlineData("", false)]
    [InlineData("\n", false)]
    public void HasPid_DetectsProcessIds(string output, bool expected)
        => Assert.Equal(expected, AdbOutputParser.HasPid(output));

    [Theory]
    [InlineData(0, 1080, 2400)]
    [InlineData(1, 2400, 1080)]
    [InlineData(2, 1080, 2400)]
    [InlineData(3, 2400, 1080)]
    public void ApplyRotation_SwapsOnLandscape(int rotation, int width, int height)
        => Assert.Equal(new Size(width, height), AdbOutputParser.ApplyRotation(new Size(1080, 2400), rotation));
}
