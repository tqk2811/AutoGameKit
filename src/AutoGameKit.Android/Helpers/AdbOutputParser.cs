using System.Drawing;
using System.Text.RegularExpressions;

namespace AutoGameKit.Android.Helpers;

/// <summary>Parses text printed by adb shell commands.</summary>
internal static partial class AdbOutputParser
{
    [GeneratedRegex(@"^\s*(?<kind>Physical|Override) size:\s*(?<w>\d+)x(?<h>\d+)", RegexOptions.Multiline)]
    private static partial Regex WmSizeRegex();

    [GeneratedRegex(@"SurfaceOrientation:\s*(?<r>\d)")]
    private static partial Regex SurfaceOrientationRegex();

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

    /// <summary>Reads display rotation (0..3) from <c>dumpsys input</c>; null when not found.</summary>
    public static int? ParseSurfaceOrientation(string output)
    {
        Match match = SurfaceOrientationRegex().Match(output);
        return match.Success ? int.Parse(match.Groups["r"].Value) : null;
    }

    /// <summary>Swaps width and height when the display is rotated by 90 or 270 degrees.</summary>
    public static Size ApplyRotation(Size naturalSize, int? rotation)
        => rotation is 1 or 3 ? new Size(naturalSize.Height, naturalSize.Width) : naturalSize;
}
