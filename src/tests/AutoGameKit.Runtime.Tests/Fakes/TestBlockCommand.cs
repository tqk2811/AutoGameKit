using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Commands;

namespace AutoGameKit.Runtime.Tests.Fakes;

// Plugin-style command of the test assembly, registered with CommandCatalog.RegisterAssembly.

/// <summary>Waits until cancelled; branch <c>next</c>.</summary>
public sealed class TestBlockCommand : RuntimeCommand
{
    public override string TypeId => "test.block";

    public override string DisplayName => "Test block";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch, Branch(BranchIds.Timeout, "timeout")];

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        await Task.Delay(Timeout.Infinite, context.CancellationToken);
        return BranchIds.Next;
    }
}
