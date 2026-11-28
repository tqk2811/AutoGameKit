using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Taps a point.</summary>
public sealed class TapCommand : ActionCommand
{
    public const string Id = "action.tap";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters = [Parameter(PointParameter, "Điểm", ParameterKind.Point, required: true)];

    public override string TypeId => Id;

    public override string DisplayName => "Chạm";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override async Task<string> ActAsync(CommandContext context)
    {
        await context.Device.TapAsync(await context.ScaleToScreenAsync(context.GetRequiredPoint(PointParameter)), context.CancellationToken);
        return BranchIds.Next;
    }
}
