using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Application;

/// <summary>Force-stops an app. Branches: <c>success</c>, <c>failure</c> (not Android).</summary>
public sealed class CloseAppCommand : AppCommand
{
    public const string Id = "app.close";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters = [PackageDefinition];

    public override string TypeId => Id;

    public override string DisplayName => "Đóng ứng dụng";

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => SuccessFailure;

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        if (context.Android is not { } android)
            return BranchIds.Failure;
        await android.StopAppAsync(context.GetRequiredString(PackageParameter), context.CancellationToken);
        context.InvalidateScreen();
        return BranchIds.Success;
    }
}
