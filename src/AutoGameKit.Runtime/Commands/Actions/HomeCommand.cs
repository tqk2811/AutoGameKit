using AutoGameKit.Device.Enums;
using AutoGameKit.Graph.Commands;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Android Home; other devices get the <see cref="DeviceKey.AppHome"/> key.</summary>
public sealed class HomeCommand : ActionCommand
{
    public const string Id = "action.home";

    public override string TypeId => Id;

    public override string DisplayName => "Home (Android)";

    protected override async Task<string> ActAsync(CommandContext context)
    {
        if (context.Android is { } android)
            await android.HomeAsync(context.CancellationToken);
        else
            await context.Device.KeyAsync(DeviceKey.AppHome, context.CancellationToken);
        return BranchIds.Next;
    }
}
