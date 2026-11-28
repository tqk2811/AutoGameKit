using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Helpers;

namespace AutoGameKit.Runtime.Commands.Data;

/// <summary>Adds <c>amount</c> (negative to decrease) to a numeric variable; an unset variable counts as 0. Branch: <c>next</c>.</summary>
public sealed class IncrementCommand : RuntimeCommand
{
    public const string Id = "data.increment";
    public const string VariableParameter = "variable";
    public const string AmountParameter = "amount";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(VariableParameter, "Biến", ParameterKind.Variable, required: true),
        Parameter(AmountParameter, "Cộng thêm (âm để trừ)", ParameterKind.Number, fallback: 1),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Tăng/giảm biến";

    public override string Group => CommandGroups.Data;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        string name = context.GetRequiredString(VariableParameter);
        object? current = context.Variables.Get(name);
        double value = current is null
            ? 0
            : RuntimeValues.ToNumber(current) ?? throw new InvalidOperationException($"Variable '{name}' is not a number: '{RuntimeValues.ToText(current)}'.");
        context.Variables.Set(name, value + context.GetNumber(AmountParameter, 1));
        return Task.FromResult(BranchIds.Next);
    }
}
