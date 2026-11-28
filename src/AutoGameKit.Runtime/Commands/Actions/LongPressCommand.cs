using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Touches and holds a point.</summary>
public sealed class LongPressCommand : ActionCommand
{
    public const string Id = "action.longPress";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(PointParameter, "Điểm", ParameterKind.Point, required: true),
        Parameter(DurationParameter, "Giữ (ms)", ParameterKind.Duration, fallback: 1000),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Chạm giữ";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override async Task<string> ActAsync(CommandContext context)
    {
        await context.Device.LongPressAsync(await context.ScaleToScreenAsync(context.GetRequiredPoint(PointParameter)),
            context.GetDuration(DurationParameter, TimeSpan.FromSeconds(1)), context.CancellationToken);
        return BranchIds.Next;
    }
}
