using AutoGameKit.Device.Interfaces;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Application;

/// <summary>Base of the app commands (Android only for now): a package name parameter.</summary>
public abstract class AppCommand : RuntimeCommand
{
    public const string PackageParameter = "package";

    protected static readonly ParameterDefinition PackageDefinition =
        Parameter(PackageParameter, "Gói ứng dụng", ParameterKind.String, required: true, description: "Ví dụ: com.example.game");

    protected static readonly IReadOnlyList<BranchDefinition> SuccessFailure =
        [Branch(BranchIds.Success, "Thành công"), Branch(BranchIds.Failure, "Thất bại")];

    public override string Group => CommandGroups.Application;

    protected static IAndroidDevice RequireAndroid(CommandContext context)
        => context.Android ?? throw new NotSupportedException($"'{context.Node.Node.Type}' needs an Android device; {context.Device.Info.Key} is not one.");
}
