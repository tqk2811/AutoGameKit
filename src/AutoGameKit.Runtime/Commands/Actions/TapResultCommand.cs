using System.Collections;
using System.Drawing;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Helpers;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>
/// Taps the center of a find result stored in a variable (a match, a list of matches with <c>index</c>, a point
/// or a region), shifted by <c>offsetX</c>/<c>offsetY</c>. Result coordinates are already device pixels (no rescaling);
/// the offsets are picked on the design resolution like any graph point and are rescaled to the device screen.
/// Branches: <c>next</c>, <c>notFound</c> (variable empty or index out of range).
/// <para>
/// The variable holds what the find command saw WHEN IT RAN: if the screen changed since (an action, a wait),
/// the result may be stale and the tap may miss. Find again right before tapping when the screen can move.
/// </para>
/// </summary>
public sealed class TapResultCommand : ActionCommand
{
    public const string Id = "action.tapResult";
    public const string VariableParameter = "variable";
    public const string IndexParameter = "index";
    public const string OffsetXParameter = "offsetX";
    public const string OffsetYParameter = "offsetY";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(VariableParameter, "Biến kết quả tìm ảnh", ParameterKind.Variable, required: true),
        Parameter(IndexParameter, "Thứ tự (danh sách)", ParameterKind.Integer, fallback: 0),
        Parameter(OffsetXParameter, "Lệch X", ParameterKind.Integer, fallback: 0),
        Parameter(OffsetYParameter, "Lệch Y", ParameterKind.Integer, fallback: 0),
    ];

    private static readonly IReadOnlyList<BranchDefinition> _branches = [NextBranch, Branch(BranchIds.NotFound, "Không có kết quả")];

    public override string TypeId => Id;

    public override string DisplayName => "Chạm vào kết quả tìm ảnh";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    protected override async Task<string> ActAsync(CommandContext context)
    {
        object? value = context.Variables.Get(context.GetRequiredString(VariableParameter));
        if (value is IList list)
        {
            long index = context.GetInteger(IndexParameter, 0);
            value = index >= 0 && index < list.Count ? list[(int)index] : null;
        }
        if (RuntimeValues.ToPoint(value) is not Point point)
            return BranchIds.NotFound;
        Point offset = new((int)context.GetInteger(OffsetXParameter, 0), (int)context.GetInteger(OffsetYParameter, 0));
        if (offset != Point.Empty)
            point.Offset(await context.ScaleToScreenAsync(offset));
        await context.Device.TapAsync(point, context.CancellationToken);
        return BranchIds.Next;
    }
}
