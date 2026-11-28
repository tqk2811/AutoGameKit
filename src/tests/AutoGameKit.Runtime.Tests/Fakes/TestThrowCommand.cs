using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Runtime.Commands;

namespace AutoGameKit.Runtime.Tests.Fakes;

// Plugin-style command of the test assembly, registered with CommandCatalog.RegisterAssembly.

/// <summary>Throws; branches <c>next</c> and <c>failure</c>.</summary>
public sealed class TestThrowCommand : RuntimeCommand
{
    public override string TypeId => "test.throw";

    public override string DisplayName => "Test throw";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch, Branch(BranchIds.Failure, "failure")];

    public override Task<string> ExecuteAsync(CommandContext context) => throw new InvalidOperationException("boom");
}
