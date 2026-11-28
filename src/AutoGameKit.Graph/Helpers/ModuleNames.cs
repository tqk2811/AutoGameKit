namespace AutoGameKit.Graph.Helpers;

/// <summary>Rules for module names, which are also file names under <c>modules/</c>.</summary>
public static class ModuleNames
{
    private static readonly HashSet<string> _reservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        // Windows also reserves the superscript digits 1, 2 and 3 after COM and LPT.
        "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
        "CONIN$", "CONOUT$",
    };

    // Fixed list instead of Path.GetInvalidFileNameChars(): that one differs between Windows and
    // Linux, and a project must open on both.
    private static readonly char[] _invalidChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public const int MaxLength = 100;

    /// <summary>
    /// True when <paramref name="name"/> can be used as a module file name on every platform:
    /// not empty, no path or wildcard characters, no control characters, no leading/trailing
    /// space, no leading dot (hidden file on Linux) or trailing dot, not a reserved Windows device name.
    /// </summary>
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxLength)
            return false;
        if (name != name.Trim() || name.StartsWith('.') || name.EndsWith('.'))
            return false;
        if (name.IndexOfAny(_invalidChars) >= 0 || name.Any(char.IsControl))
            return false;
        string stem = name.Split('.')[0];
        return !_reservedNames.Contains(stem);
    }
}
