using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;

namespace AutoGameKit.Runtime.Commands.Control;

/// <summary>Branches on a condition (see <see cref="Expressions.CompiledExpression"/>). Branches: <c>true</c>, <c>false</c>.</summary>
public sealed class IfCommand : RuntimeCommand
{
    public const string Id = "control.if";
    public const string ConditionParameter = "condition";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(ConditionParameter, "Điều kiện", ParameterKind.Expression, required: true,
            description: "Ví dụ: count >= 3 and not done"),
    ];

    private static readonly IReadOnlyList<BranchDefinition> _branches =
        [Branch(BranchIds.True, "Đúng"), Branch(BranchIds.False, "Sai")];

    public override string TypeId => Id;

    public override string DisplayName => "Rẽ nhánh theo điều kiện";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ExpressionChecks.Validate(context, ConditionParameter);

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        bool result = context.Expressions.EvaluateBool(context.GetRequiredString(ConditionParameter), context.Variables);
        return Task.FromResult(result ? BranchIds.True : BranchIds.False);
    }
}
