using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>
/// Base of the device actions: runs <see cref="ActAsync"/>, then forgets the cached screen (the action changed
/// it). Points are in the project's design resolution and rescaled (<see cref="CommandContext.ScaleToScreenAsync"/>).
/// Branch: <c>next</c>.
/// </summary>
public abstract class ActionCommand : RuntimeCommand
{
    public const string PointParameter = "point";
    public const string DurationParameter = "durationMs";

    public override string Group => CommandGroups.Action;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        string branch = await ActAsync(context);
        context.InvalidateScreen();
        return branch;
    }

    protected abstract Task<string> ActAsync(CommandContext context);
}
