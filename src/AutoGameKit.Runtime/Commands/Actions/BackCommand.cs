using AutoGameKit.Device.Enums;
using AutoGameKit.Graph.Commands;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Android Back; other devices get the <see cref="DeviceKey.Back"/> key.</summary>
public sealed class BackCommand : ActionCommand
{
    public const string Id = "action.back";

    public override string TypeId => Id;

    public override string DisplayName => "Back (Android)";

    protected override async Task<string> ActAsync(CommandContext context)
    {
        if (context.Android is { } android)
            await android.BackAsync(context.CancellationToken);
        else
            await context.Device.KeyAsync(DeviceKey.Back, context.CancellationToken);
        return BranchIds.Next;
    }
}
