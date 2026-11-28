using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Finds every occurrence of a template; stores the list of matches in <c>variable</c> and their number in
/// <c>countVariable</c>. Branches: <c>found</c> (at least one), <c>notFound</c>.
/// </summary>
public sealed class FindAllImagesCommand : RecognitionCommand
{
    public const string Id = "recognition.findAllImages";
    public const string MaxResultsParameter = "maxResults";
    public const string CountVariableParameter = "countVariable";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        .. TemplateParameters(),
        Parameter(MaxResultsParameter, "Tối đa", ParameterKind.Integer, fallback: 20),
        Parameter(VariableParameter, "Lưu danh sách vào biến", ParameterKind.Variable),
        Parameter(CountVariableParameter, "Lưu số lượng vào biến", ParameterKind.Variable),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Tìm nhiều ảnh";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, NotFoundBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ValidateTemplate(context);

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        SearchImage screen = await context.GetScreenAsync();
        int max = (int)Math.Clamp(context.GetInteger(MaxResultsParameter, 20), 1, 1000);
        IReadOnlyList<MatchResult> matches = RequireMatcher(context).FindAll(screen, ReadTemplate(context), max);
        context.SetOutput(VariableParameter, matches.Cast<object?>().ToList());
        context.SetOutput(CountVariableParameter, (long)matches.Count);
        return matches.Count == 0 ? BranchIds.NotFound : BranchIds.Found;
    }
}
