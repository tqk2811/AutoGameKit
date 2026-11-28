using System.Drawing;
using AutoGameKit.Core.Extensions;

namespace AutoGameKit.Core.Tests;

public class GeometryExtensionsTests
{
    [Fact]
    public void Center_ReturnsMiddlePoint()
        => Assert.Equal(new Point(15, 30), new Rectangle(10, 20, 10, 20).Center());

    [Fact]
    public void Scale_MapsBetweenResolutions()
        => Assert.Equal(new Point(960, 540), new Point(640, 360).Scale(new Size(1280, 720), new Size(1920, 1080)));

    [Fact]
    public void Scale_RejectsEmptySourceSize()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new Point(1, 1).Scale(Size.Empty, new Size(10, 10)));

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(9, 9, true)]
    [InlineData(10, 5, false)]
    [InlineData(-1, 5, false)]
    public void IsInside_ChecksBounds(int x, int y, bool expected)
        => Assert.Equal(expected, new Point(x, y).IsInside(new Size(10, 10)));
}
