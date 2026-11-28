using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;

namespace AutoGameKit.Runtime.Commands.Data;

/// <summary>Sets a variable to the value of an expression (<c>'text'</c>, <c>3</c>, <c>count + 1</c>...). Branch: <c>next</c>.</summary>
public sealed class SetVariableCommand : RuntimeCommand
{
    public const string Id = "data.set";
    public const string VariableParameter = "variable";
    public const string ValueParameter = "value";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(VariableParameter, "Biến", ParameterKind.Variable, required: true),
        Parameter(ValueParameter, "Giá trị (biểu thức)", ParameterKind.Expression, required: true),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Gán biến";

    public override string Group => CommandGroups.Data;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ExpressionChecks.Validate(context, ValueParameter);

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        context.Variables.Set(context.GetRequiredString(VariableParameter), context.Evaluate(ValueParameter));
        return Task.FromResult(BranchIds.Next);
    }
}
