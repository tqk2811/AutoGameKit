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

    [Theory]
    [InlineData("    SurfaceOrientation: 1\n", 1)]
    [InlineData("  Viewport INTERNAL\n    SurfaceOrientation: 0", 0)]
    public void ParseSurfaceOrientation_ReadsRotation(string output, int expected)
        => Assert.Equal(expected, AdbOutputParser.ParseSurfaceOrientation(output));

    [Theory]
    [InlineData(0, 1080, 2400)]
    [InlineData(1, 2400, 1080)]
    [InlineData(2, 1080, 2400)]
    [InlineData(3, 2400, 1080)]
    public void ApplyRotation_SwapsOnLandscape(int rotation, int width, int height)
        => Assert.Equal(new Size(width, height), AdbOutputParser.ApplyRotation(new Size(1080, 2400), rotation));
}
