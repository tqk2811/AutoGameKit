using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Application;

/// <summary>Starts an app (optionally a given activity). Branches: <c>success</c>, <c>failure</c> (not Android, or start failed).</summary>
public sealed class OpenAppCommand : AppCommand
{
    public const string Id = "app.open";
    public const string ActivityParameter = "activity";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [PackageDefinition, Parameter(ActivityParameter, "Activity", ParameterKind.String)];

    public override string TypeId => Id;

    public override string DisplayName => "Mở ứng dụng";

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => SuccessFailure;

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        if (context.Android is not { } android)
            return BranchIds.Failure;
        string activity = context.GetString(ActivityParameter) ?? "";
        await android.StartAppAsync(context.GetRequiredString(PackageParameter), activity.Length == 0 ? null : activity, context.CancellationToken);
        context.InvalidateScreen();
        return BranchIds.Success;
    }
}
