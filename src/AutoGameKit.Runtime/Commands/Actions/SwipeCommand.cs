using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Swipes from one point to another.</summary>
public sealed class SwipeCommand : ActionCommand
{
    public const string Id = "action.swipe";
    public const string FromParameter = "from";
    public const string ToParameter = "to";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(FromParameter, "Từ", ParameterKind.Point, required: true),
        Parameter(ToParameter, "Đến", ParameterKind.Point, required: true),
        Parameter(DurationParameter, "Thời gian vuốt (ms)", ParameterKind.Duration, fallback: 300),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Vuốt";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override async Task<string> ActAsync(CommandContext context)
    {
        await context.Device.SwipeAsync(
            await context.ScaleToScreenAsync(context.GetRequiredPoint(FromParameter)),
            await context.ScaleToScreenAsync(context.GetRequiredPoint(ToParameter)),
            context.GetDuration(DurationParameter, TimeSpan.FromMilliseconds(300)), context.CancellationToken);
        return BranchIds.Next;
    }
}
