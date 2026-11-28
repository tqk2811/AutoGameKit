using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Vision.Models;

namespace AutoGameKit.Runtime.Commands.Recognition;

/// <summary>
/// Waits until a template shows up, capturing every interval. Branches: <c>found</c>, <c>timeout</c>
/// (left unconnected it means stuck).
/// </summary>
public sealed class WaitImageCommand : RecognitionCommand
{
    public const string Id = "recognition.waitImage";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [.. TemplateParameters(), .. WaitParameters(), Parameter(VariableParameter, "Lưu kết quả vào biến", ParameterKind.Variable)];

    public override string TypeId => Id;

    public override string DisplayName => "Chờ ảnh";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [FoundBranch, TimeoutBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ValidateTemplate(context);

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        TemplateImage template = ReadTemplate(context);
        MatchResult? match = null;
        bool found = await PollAsync(context, async () =>
        {
            match = RequireMatcher(context).Find(await context.GetScreenAsync(), template);
            return match is not null;
        });
        context.SetOutput(VariableParameter, match);
        return found ? BranchIds.Found : BranchIds.Timeout;
    }
}
