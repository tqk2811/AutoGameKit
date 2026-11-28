using AutoGameKit.Device.Interfaces;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime.Commands.Application;

/// <summary>
/// Checks whether an app is running. Branches: <c>true</c>, <c>false</c>, and <c>failure</c> when the device cannot
/// tell (not an Android device: other platforms have no app management yet).
/// </summary>
public sealed class IsAppRunningCommand : AppCommand
{
    public const string Id = "app.isRunning";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters = [PackageDefinition];

    private static readonly IReadOnlyList<BranchDefinition> _branches =
        [Branch(BranchIds.True, "Đang chạy"), Branch(BranchIds.False, "Không chạy"), Branch(BranchIds.Failure, "Không kiểm tra được")];

    public override string TypeId => Id;

    public override string DisplayName => "Kiểm tra ứng dụng đang chạy";

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        if (context.Android is not IAndroidDevice android)
        {
            context.Logger.LogWarning("'{Node}' cannot check apps on {Device} (not Android); it takes failure.", context.Node.Id, context.Device.Info.Key);
            return BranchIds.Failure;
        }
        bool running = await android.IsAppRunningAsync(context.GetRequiredString(PackageParameter), context.CancellationToken);
        return running ? BranchIds.True : BranchIds.False;
    }
}
