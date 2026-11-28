using System.Text;

namespace AutoGameKit.Android.Helpers;

/// <summary>Builds the argument of <c>adb shell input text</c>.</summary>
internal static class AdbTextEscaper
{
    /// <summary>
    /// Quotes text for <c>input text</c>. The string crosses two parsers: the Windows command line of
    /// adb.exe (where <c>"</c> must be escaped) and the device <c>sh</c> (handled by single quotes, a
    /// literal <c>'</c> becomes <c>'\''</c>). <c>input text</c> itself reads <c>%s</c> as a space.
    /// </summary>
    public static string Quote(string text)
    {
        StringBuilder builder = new(text.Length + 8);
        builder.Append('\'');
        foreach (char c in text)
        {
            switch (c)
            {
                case ' ':
                    builder.Append("%s");
                    break;
                case '\'':
                    builder.Append(@"'\''");
                    break;
                case '"':
                    builder.Append(@"\""");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }
        builder.Append('\'');
        return builder.ToString();
    }
}
