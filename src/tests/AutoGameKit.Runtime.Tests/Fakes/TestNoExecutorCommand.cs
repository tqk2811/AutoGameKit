using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;

namespace AutoGameKit.Runtime.Tests.Fakes;

// Plugin-style command of the test assembly, registered with CommandCatalog.RegisterAssembly.

/// <summary>Declared only, no executor: a project using it must be refused.</summary>
public sealed class TestNoExecutorCommand : CommandDefinition
{
    public override string TypeId => "test.noExecutor";

    public override string DisplayName => "No executor";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    protected override IReadOnlyList<BranchDefinition> Branches => [new BranchDefinition { Id = "next", DisplayName = "next" }];
}
