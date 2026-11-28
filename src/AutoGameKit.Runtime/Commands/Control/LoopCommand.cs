using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Control;

/// <summary>
/// Counted loop: the first <c>count</c> visits take <c>loop</c> (connect the body back to this node), the next
/// one takes <c>done</c> and resets the counter. The counter lives per module call, and is copied to the
/// <c>counter</c> variable (0-based index of the iteration) when one is named.
/// Each iteration counts as progress for the endless-loop detection.
/// </summary>
public sealed class LoopCommand : RuntimeCommand
{
    public const string Id = "control.loop";
    public const string CountParameter = "count";
    public const string CounterParameter = "counter";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(CountParameter, "Số lần", ParameterKind.Integer, required: true, fallback: 1),
        Parameter(CounterParameter, "Biến đếm", ParameterKind.Variable),
    ];

    private static readonly IReadOnlyList<BranchDefinition> _branches =
        [Branch(RuntimeBranchIds.Loop, "Lặp"), Branch(RuntimeBranchIds.Done, "Xong")];

    public override string TypeId => Id;

    public override string DisplayName => "Lặp";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        long count = context.GetInteger(CountParameter, 1);
        long done = context.GetNodeState() is long value ? value : 0;
        if (done < count)
        {
            context.SetNodeState(done + 1);
            context.SetOutput(CounterParameter, done);
            context.ReportProgress();
            return Task.FromResult(RuntimeBranchIds.Loop);
        }
        context.SetNodeState(null);
        return Task.FromResult(RuntimeBranchIds.Done);
    }
}
