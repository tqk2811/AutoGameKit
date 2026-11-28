using System.Drawing;
using System.Text.RegularExpressions;

namespace AutoGameKit.Android.Helpers;

/// <summary>Parses text printed by adb and adb shell commands.</summary>
internal static partial class AdbOutputParser
{
    [GeneratedRegex(@"^\s*(?<kind>Physical|Override) size:\s*(?<w>\d+)x(?<h>\d+)", RegexOptions.Multiline)]
    private static partial Regex WmSizeRegex();

    // One viewport of "dumpsys display" (mViewports=[...] on Android 10+, mDefaultViewport=... before).
    [GeneratedRegex(@"DisplayViewport\{(?<body>[^}]*)\}")]
    private static partial Regex ViewportRegex();

    [GeneratedRegex(@"\bdisplayId=(?<id>\d+)")]
    private static partial Regex ViewportDisplayIdRegex();

    [GeneratedRegex(@"\borientation=(?<r>\d)")]
    private static partial Regex ViewportOrientationRegex();

    // Fallback: the logical display info line of display 0 (one line, may contain nested braces).
    [GeneratedRegex(@"mOverrideDisplayInfo=DisplayInfo\{.*?\bdisplayId 0\b.*?\brotation (?<r>\d)")]
    private static partial Regex OverrideDisplayInfoRegex();

    [GeneratedRegex(@"^(?<serial>\S+)\s+(?<state>\S+)", RegexOptions.Multiline)]
    private static partial Regex DevicesLineRegex();

    // "mResumedActivity: ActivityRecord{1a2b u0 com.pkg/.Main t12}" (Android 9-) or
    // "topResumedActivity=ActivityRecord{1a2b u0 com.pkg/.Main t12}" (Android 10+).
    [GeneratedRegex(@"(?:mResumedActivity|topResumedActivity|ResumedActivity)\s*[:=]\s*ActivityRecord\{\S+\s+u\d+\s+(?<pkg>[A-Za-z0-9_.]+)/")]
    private static partial Regex ResumedActivityRegex();

    /// <summary>
    /// Reads <c>wm size</c> output ("Physical size: 1080x1920" and optionally "Override size: ...").
    /// The override wins because that is the size apps and input actually use.
    /// </summary>
    public static Size? ParseWmSize(string output)
    {
        Size? physical = null;
        Size? overridden = null;
        foreach (Match match in WmSizeRegex().Matches(output))
        {
            Size size = new(int.Parse(match.Groups["w"].Value), int.Parse(match.Groups["h"].Value));
            if (match.Groups["kind"].Value == "Override")
                overridden = size;
            else
                physical = size;
        }
        return overridden ?? physical;
    }

    /// <summary>
    /// Rotation (0..3) of the default display (id 0) from <c>dumpsys display</c>; null when not found.
    /// Uses the valid viewport of display 0 (the internal one first), so secondary displays and
    /// invalid placeholder viewports are ignored; falls back to the override display info of display 0.
    /// </summary>
    public static int? ParseDisplayOrientation(string output)
    {
        int? fallback = null;
        foreach (Match match in ViewportRegex().Matches(output))
        {
            string body = match.Groups["body"].Value;
            Match id = ViewportDisplayIdRegex().Match(body);
            Match orientation = ViewportOrientationRegex().Match(body);
            if (!id.Success || id.Groups["id"].Value != "0" || !orientation.Success)
                continue;
            if (body.Contains("valid=false", StringComparison.Ordinal))
                continue;
            int value = int.Parse(orientation.Groups["r"].Value);
            if (body.Contains("type=INTERNAL", StringComparison.Ordinal) || !body.Contains("type=", StringComparison.Ordinal))
                return value;
            fallback ??= value;
        }
        if (fallback is not null)
            return fallback;
        Match info = OverrideDisplayInfoRegex().Match(output);
        return info.Success ? int.Parse(info.Groups["r"].Value) : null;
    }

    /// <summary>Swaps width and height when the display is rotated by 90 or 270 degrees.</summary>
    public static Size ApplyRotation(Size naturalSize, int? rotation)
        => rotation is 1 or 3 ? new Size(naturalSize.Height, naturalSize.Width) : naturalSize;

    /// <summary>Serials of <c>adb devices</c> lines in state "device" (online and authorized).</summary>
    public static IReadOnlyList<string> ParseOnlineDevices(string output)
        => output.Split('\n')
            .Select(x => x.Trim())
            .Where(x => x.Length > 0 && !x.StartsWith("List of devices", StringComparison.Ordinal) && !x.StartsWith('*'))
            .Select(x => DevicesLineRegex().Match(x))
            .Where(x => x.Success && x.Groups["state"].Value == "device")
            .Select(x => x.Groups["serial"].Value)
            .ToList();

    /// <summary>Package of the resumed (foreground) activity in <c>dumpsys activity activities</c>; null when none.</summary>
    public static string? ParseResumedPackage(string output)
    {
        Match match = ResumedActivityRegex().Match(output);
        return match.Success ? match.Groups["pkg"].Value : null;
    }

    /// <summary>True when <c>pidof</c> printed at least one process id.</summary>
    public static bool HasPid(string pidofOutput)
        => pidofOutput.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Any(x => x.All(char.IsAsciiDigit));
}
