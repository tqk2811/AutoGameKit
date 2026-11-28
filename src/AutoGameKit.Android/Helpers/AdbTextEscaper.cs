using System.Text;

namespace AutoGameKit.Android.Helpers;

/// <summary>Builds the device shell commands that type text with <c>input text</c>.</summary>
internal static class AdbTextEscaper
{
    /// <summary>
    /// Returns the <c>input text</c> commands that type <paramref name="text"/>, in order.
    /// <para>
    /// Each command reaches the device <c>sh</c> unchanged (it is one argv entry of
    /// <c>adb shell</c>, see <see cref="AdbClient"/>), so only <c>sh</c> quoting is needed: the text sits
    /// in single quotes, where nothing (<c>$ ` \ "</c>) is special, and a literal <c>'</c> becomes
    /// <c>'\''</c>. <c>input text</c> itself turns <c>%s</c> into a space, so spaces are sent as
    /// <c>%s</c>; a literal <c>%</c> followed by <c>s</c> cannot be written in one command, so the text
    /// is split right after that <c>%</c> and typed by two commands.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> BuildInputTextCommands(string text)
    {
        List<string> commands = [];
        StringBuilder chunk = new();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case ' ':
                    chunk.Append("%s");
                    break;
                case '\'':
                    chunk.Append(@"'\''");
                    break;
                default:
                    chunk.Append(c);
                    break;
            }
            if (c == '%' && i + 1 < text.Length && text[i + 1] == 's')
                Flush();
        }
        Flush();
        return commands;

        void Flush()
        {
            if (chunk.Length == 0)
                return;
            commands.Add($"input text '{chunk}'");
            chunk.Clear();
        }
    }
}
