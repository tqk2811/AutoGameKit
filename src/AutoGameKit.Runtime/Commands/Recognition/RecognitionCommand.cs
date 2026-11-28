using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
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
        yield return Parameter(GrayscaleParameter, "Ảnh xám", ParameterKind.Boolean, fallback: false);
    }

    protected static IEnumerable<ParameterDefinition> WaitParameters()
    {
        yield return Parameter(TimeoutParameter, "Chờ tối đa (ms)", ParameterKind.Duration, fallback: 10000);
        yield return Parameter(IntervalParameter, "Chụp lại mỗi (ms)", ParameterKind.Duration, fallback: 500);
    }

    public override string Group => CommandGroups.Recognition;

    protected static ITemplateMatcher RequireMatcher(CommandContext context)
        => context.Vision.Matcher ?? throw new InvalidOperationException("No template matcher configured (VisionServices.Matcher).");

    protected static TemplateImage ReadTemplate(CommandContext context) => new()
    {
        Path = context.GetRequiredString(TemplateParameter),
        Threshold = context.GetNumber(ThresholdParameter, 0.9),
        SearchRegion = context.GetRegion(RegionParameter),
        Grayscale = context.GetBoolean(GrayscaleParameter, false),
    };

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
