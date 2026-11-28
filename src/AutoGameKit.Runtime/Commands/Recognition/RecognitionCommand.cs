using System.Text.Json;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Vision.Enums;
using AutoGameKit.Vision.Interfaces;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>Shared parameters and helpers of the recognition commands (they read the cached screen, never act).</summary>
public abstract class RecognitionCommand : RuntimeCommand
{
    public const string TemplateParameter = "template";
    public const string ThresholdParameter = "threshold";
    public const string RegionParameter = "region";
    public const string GrayscaleParameter = "grayscale";
    public const string ScaleModeParameter = "scaleMode";
    public const string CoarseFactorParameter = "coarseFactor";
    public const string VariableParameter = "variable";
    public const string TimeoutParameter = "timeoutMs";
    public const string IntervalParameter = "intervalMs";

    protected static readonly BranchDefinition FoundBranch = Branch(BranchIds.Found, "Tìm thấy");
    protected static readonly BranchDefinition NotFoundBranch = Branch(BranchIds.NotFound, "Không thấy");
    protected static readonly BranchDefinition TimeoutBranch = Branch(BranchIds.Timeout, "Hết giờ", unconnectedMeansStuck: true);

    protected static IEnumerable<ParameterDefinition> TemplateParameters()
    {
        yield return Parameter(TemplateParameter, "Ảnh mẫu", ParameterKind.Template, required: true);
        yield return Parameter(ThresholdParameter, "Ngưỡng giống", ParameterKind.Number, fallback: 0.9);
        yield return Parameter(RegionParameter, "Vùng tìm", ParameterKind.Region, description: "Bỏ trống = cả màn hình");
        yield return Parameter(GrayscaleParameter, "Ảnh xám", ParameterKind.Boolean, fallback: false,
            description: "Nhanh hơn, nhưng không phân biệt được màu chỉ khác sắc độ");
        yield return Parameter(ScaleModeParameter, "Co giãn mẫu", ParameterKind.Enum, fallback: nameof(ScaleMode.Uniform),
            description: "Uniform: giữ tỉ lệ; Stretch: co giãn từng trục", values: Enum.GetNames<ScaleMode>());
        yield return Parameter(CoarseFactorParameter, "Tìm thô trước (hệ số)", ParameterKind.Number,
            description: "0 < hệ số < 1, vd 0.5: tìm trên ảnh thu nhỏ rồi tinh chỉnh; bỏ trống = tìm cỡ đầy đủ");
    }

    /// <summary>Checks <c>coarseFactor</c> of a node (<c>scaleMode</c> is checked by the validator against its enum values).</summary>
    protected static IEnumerable<GraphIssue> ValidateTemplate(NodeValidationContext context)
    {
        if (context.Node.Parameters.TryGetValue(CoarseFactorParameter, out JsonElement factor) && !IsCoarseFactor(factor))
            yield return context.CreateIssue(IssueCode.InvalidParameterValue, "The coarse factor must be a number between 0 and 1 (both excluded).", CoarseFactorParameter);
    }

    protected static IEnumerable<ParameterDefinition> WaitParameters()
    {
        yield return Parameter(TimeoutParameter, "Chờ tối đa (ms)", ParameterKind.Duration, fallback: 10000);
        yield return Parameter(IntervalParameter, "Chụp lại mỗi (ms)", ParameterKind.Duration, fallback: 500);
    }

    public override string Group => CommandGroups.Recognition;

    protected static ITemplateMatcher RequireMatcher(CommandContext context)
        => context.Vision.Matcher ?? throw new InvalidOperationException("No template matcher configured (VisionServices.Matcher).");

    protected static TemplateImage ReadTemplate(CommandContext context)
    {
        ScaleMode mode = ScaleMode.Uniform;
        if (context.GetString(ScaleModeParameter) is string text && !TryParseScaleMode(text, out mode))
            throw new InvalidOperationException($"'{text}' is not a scale mode.");
        double? coarse = null;
        if (context.Node.Parameters.TryGetValue(CoarseFactorParameter, out JsonElement factor) && factor.ValueKind != JsonValueKind.Null)
        {
            coarse = IsCoarseFactor(factor)
                ? factor.GetDouble()
                : throw new InvalidOperationException("The coarse factor must be a number between 0 and 1 (both excluded).");
        }
        return new TemplateImage
        {
            Path = context.GetRequiredString(TemplateParameter),
            Threshold = context.GetNumber(ThresholdParameter, 0.9),
            SearchRegion = context.GetRegion(RegionParameter),
            Grayscale = context.GetBoolean(GrayscaleParameter, false),
            ScaleMode = mode,
            CoarseFactor = coarse,
        };
    }

    private static bool TryParseScaleMode(string text, out ScaleMode mode)
        => Enum.TryParse(text, ignoreCase: true, out mode) && Enum.IsDefined(mode) && !int.TryParse(text, out _);

    // Null means "not set" and is fine.
    private static bool IsCoarseFactor(JsonElement value)
        => value.ValueKind == JsonValueKind.Null
            || (value.ValueKind == JsonValueKind.Number && value.GetDouble() is double f && f > 0 && f < 1);

    /// <summary>
    /// Runs <paramref name="probe"/> on a fresh screen every interval until it returns true or the
    /// <c>timeoutMs</c> parameter passes. The first probe uses the cached screen when there is one.
    /// </summary>
    protected static async Task<bool> PollAsync(CommandContext context, Func<Task<bool>> probe)
    {
        TimeSpan timeout = context.GetDuration(TimeoutParameter, TimeSpan.FromSeconds(10));
        TimeSpan interval = context.GetDuration(IntervalParameter, TimeSpan.FromMilliseconds(500));
        long start = context.Time.GetTimestamp();
        while (true)
        {
            if (await probe())
                return true;
            if (context.Time.GetElapsedTime(start) + interval > timeout)
                return false;
            await context.DelayAsync(interval);
            context.InvalidateScreen();
        }
    }
}
