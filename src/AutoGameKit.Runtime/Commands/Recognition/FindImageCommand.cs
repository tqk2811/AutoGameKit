using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>Finds a template on the screen and stores the <see cref="MatchResult"/> in <c>variable</c>. Branches: <c>found</c>, <c>notFound</c>.</summary>
public sealed class FindImageCommand : RecognitionCommand
{
    public const string Id = "recognition.findImage";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [.. TemplateParameters(), Parameter(VariableParameter, "Lưu kết quả vào biến", ParameterKind.Variable)];

    public override string TypeId => Id;

    public override string DisplayName => "Tìm ảnh";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, NotFoundBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ValidateTemplate(context);

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        SearchImage screen = await context.GetScreenAsync();
        MatchResult? match = RequireMatcher(context).Find(screen, ReadTemplate(context));
        context.SetOutput(VariableParameter, match);
        return match is null ? BranchIds.NotFound : BranchIds.Found;
    }
}
