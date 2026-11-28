using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Application;

/// <summary>Checks whether an app is running. Branches: <c>true</c>, <c>false</c>; throws on a non-Android device.</summary>
public sealed class IsAppRunningCommand : AppCommand
{
    public const string Id = "app.isRunning";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters = [PackageDefinition];

    private static readonly IReadOnlyList<BranchDefinition> _branches = [Branch(BranchIds.True, "Đang chạy"), Branch(BranchIds.False, "Không chạy")];

    public override string TypeId => Id;

    public override string DisplayName => "Kiểm tra ứng dụng đang chạy";

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => _branches;

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        bool running = await RequireAndroid(context).IsAppRunningAsync(context.GetRequiredString(PackageParameter), context.CancellationToken);
        return running ? BranchIds.True : BranchIds.False;
    }
}
