using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;
using AutoGameKit.Vision.Ocr.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Reads text (in <c>region</c>, or the whole screen) and stores it in <c>variable</c>. Branches: <c>found</c>
/// when text was read (and contains <c>contains</c>, case-insensitive, when set), else <c>notFound</c>.
/// </summary>
public sealed class OcrCommand : RecognitionCommand
{
    public const string Id = "recognition.ocr";
    public const string ContainsParameter = "contains";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(RegionParameter, "Vùng đọc", ParameterKind.Region, description: "Bỏ trống = cả màn hình"),
        Parameter(ContainsParameter, "Phải chứa", ParameterKind.String, description: "Chèn biến bằng ${tên}"),
        Parameter(VariableParameter, "Lưu chữ vào biến", ParameterKind.Variable),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Đọc chữ (OCR)";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, NotFoundBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ExpressionChecks.ValidateText(context, ContainsParameter);

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        Vision.Ocr.Interfaces.IOcrEngine ocr = context.Vision.Ocr ?? throw new InvalidOperationException("No OCR engine configured (VisionServices.Ocr).");
        OcrResult result = await ocr.RecognizeAsync(await context.GetScreenAsync(), context.GetRegion(RegionParameter), context.CancellationToken);
        string text = result.Text.Trim();
        context.SetOutput(VariableParameter, text);
        bool found = context.GetText(ContainsParameter) is { Length: > 0 } expected
            ? text.Contains(expected, StringComparison.OrdinalIgnoreCase)
            : text.Length > 0;
        return found ? BranchIds.Found : BranchIds.NotFound;
    }
}
