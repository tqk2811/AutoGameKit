using AutoGameKit.Android.Helpers;

namespace AutoGameKit.Android.Tests;

public class AdbTextEscaperTests
{
    [Theory]
    [InlineData("abc", "input text 'abc'")]
    [InlineData("a b", "input text 'a%sb'")]
    [InlineData("it's", @"input text 'it'\''s'")]
    [InlineData("say \"hi\"", "input text 'say%s\"hi\"'")]
    [InlineData(@"C:\dir", @"input text 'C:\dir'")]
    [InlineData("`whoami`", "input text '`whoami`'")]
    [InlineData("$HOME", "input text '$HOME'")]
    [InlineData("a;b&c|d", "input text 'a;b&c|d'")]
    [InlineData("100%", "input text '100%'")]
    [InlineData("% x", "input text '%%sx'")]
    public void BuildInputTextCommands_QuotesForDeviceShellOnly(string text, string expected)
        => Assert.Equal([expected], AdbTextEscaper.BuildInputTextCommands(text));

    [Fact]
    public void BuildInputTextCommands_SplitsLiteralPercentS()
        => Assert.Equal(["input text 'a%'", "input text 'sb%'", "input text 's'"], AdbTextEscaper.BuildInputTextCommands("a%sb%s"));

    [Fact]
    public void BuildInputTextCommands_EmptyTextSendsNothing()
        => Assert.Empty(AdbTextEscaper.BuildInputTextCommands(""));

    /// <summary>
    /// Replays what <c>input text</c> does on the device (<c>%s</c> → space) on what <c>sh</c> leaves of
    /// each command, and checks the concatenation is the original text.
    /// </summary>
    [Theory]
    [InlineData("a%sb% %s'\"`$\\ end")]
    [InlineData("%%s%")]
    public void BuildInputTextCommands_RoundTripsThroughInputText(string text)
    {
        string typed = string.Concat(AdbTextEscaper.BuildInputTextCommands(text).Select(c => UnquoteSh(c["input text ".Length..]).Replace("%s", " ")));
        Assert.Equal(text, typed);
    }

    /// <summary>Minimal sh unquoting of a word made of '...' segments and \' escapes.</summary>
    private static string UnquoteSh(string word)
    {
        System.Text.StringBuilder result = new();
        int i = 0;
        while (i < word.Length)
        {
            if (word[i] == '\'')
            {
                int end = word.IndexOf('\'', i + 1);
                result.Append(word, i + 1, end - i - 1);
                i = end + 1;
            }
            else if (word[i] == '\\')
            {
                result.Append(word[i + 1]);
                i += 2;
            }
            else
            {
                result.Append(word[i]);
                i++;
            }
        }
        return result.ToString();
    }
}
