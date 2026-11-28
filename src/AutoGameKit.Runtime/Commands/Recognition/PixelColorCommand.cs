using System.Drawing;
using System.Globalization;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Compares the color of one pixel with <c>color</c> (<c>#RRGGBB</c>) within <c>tolerance</c> per channel.
/// <c>sourceWidth</c>/<c>sourceHeight</c> give the resolution the point was picked at (rescaled to the screen).
/// Branches: <c>true</c>, <c>false</c>.
/// </summary>
public sealed class PixelColorCommand : RecognitionCommand
{
    public const string Id = "recognition.pixelColor";
    public const string PointParameter = "point";
    public const string ColorParameter = "color";
    public const string ToleranceParameter = "tolerance";
    public const string SourceWidthParameter = "sourceWidth";
    public const string SourceHeightParameter = "sourceHeight";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(PointParameter, "Điểm", ParameterKind.Point, required: true),
        Parameter(ColorParameter, "Màu (#RRGGBB)", ParameterKind.String, required: true),
        Parameter(ToleranceParameter, "Sai lệch mỗi kênh", ParameterKind.Integer, fallback: 10),
        Parameter(SourceWidthParameter, "Rộng màn hình lúc lấy điểm", ParameterKind.Integer),
        Parameter(SourceHeightParameter, "Cao màn hình lúc lấy điểm", ParameterKind.Integer),
    ];

    private static readonly IReadOnlyList<BranchDefinition> _branches = [Branch(BranchIds.True, "Đúng màu"), Branch(BranchIds.False, "Khác màu")];

    public override string TypeId => Id;

    public override string DisplayName => "So màu điểm ảnh";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context)
    {
        if (context.Node.GetString(ColorParameter) is string text && !TryParseColor(text, out _))
            yield return context.CreateIssue(IssueCode.InvalidParameterValue, $"'{text}' is not a #RRGGBB color.", ColorParameter);
    }

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        Vision.Interfaces.IPixelColorMatcher matcher = context.Vision.PixelColor
            ?? throw new InvalidOperationException("No pixel color matcher configured (VisionServices.PixelColor).");
        string text = context.GetRequiredString(ColorParameter);
        if (!TryParseColor(text, out Color expected))
            throw new InvalidOperationException($"'{text}' is not a #RRGGBB color.");
        long width = context.GetInteger(SourceWidthParameter, 0);
        long height = context.GetInteger(SourceHeightParameter, 0);
        Size? source = width > 0 && height > 0 ? new Size((int)width, (int)height) : null;
        bool match = matcher.IsMatch(await context.GetScreenAsync(), context.GetRequiredPoint(PointParameter), expected,
            (int)context.GetInteger(ToleranceParameter, 10), source);
        return match ? BranchIds.True : BranchIds.False;
    }

    public static bool TryParseColor(string text, out Color color)
    {
        color = Color.Empty;
        string hex = text.Trim().TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return false;
        color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return true;
    }
}
