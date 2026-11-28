using AutoGameKit.Android.Helpers;

namespace AutoGameKit.Android.Tests;

public class AdbTextEscaperTests
{
    [Theory]
    [InlineData("abc", "'abc'")]
    [InlineData("a b", "'a%sb'")]
    [InlineData("it's", @"'it'\''s'")]
    [InlineData("say \"hi\"", @"'say%s\""hi\""'")]
    [InlineData("a;b&c|d$e", "'a;b&c|d$e'")]
    public void Quote_EscapesForWindowsAndDeviceShell(string text, string expected)
        => Assert.Equal(expected, AdbTextEscaper.Quote(text));
}
