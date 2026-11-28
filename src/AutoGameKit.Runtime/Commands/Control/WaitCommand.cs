using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Control;

/// <summary>Waits a fixed time. Branch: <c>next</c>.</summary>
public sealed class WaitCommand : RuntimeCommand
{
    public const string Id = "control.wait";
    public const string DurationParameter = "durationMs";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [Parameter(DurationParameter, "Thời gian (ms)", ParameterKind.Duration, required: true, fallback: 1000)];

    public override string TypeId => Id;

    public override string DisplayName => "Chờ";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        await context.DelayAsync(context.GetDuration(DurationParameter, TimeSpan.FromSeconds(1)));
        return BranchIds.Next;
    }
}
