using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Runtime.Commands;

namespace AutoGameKit.Runtime.Tests.Fakes;

// Plugin-style commands of the test assembly, registered with CommandCatalog.RegisterAssembly.

/// <summary>Returns the branch named by parameter <c>branch</c>; declares the branches listed in <c>branches</c> plus <c>timeout</c> (stuck when unconnected).</summary>
public sealed class TestBranchCommand : RuntimeCommand
{
    public override string TypeId => "test.branch";

    public override string DisplayName => "Test branch";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters =>
    [
        Parameter("branch", "Branch", ParameterKind.String, fallback: "next"),
        Parameter("branches", "Branches", ParameterKind.String, fallback: "next"),
        Parameter("capture", "Capture", ParameterKind.Boolean, fallback: false),
    ];

    public override IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project)
        => (node.GetString("branches") ?? "next").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Branch(x, x))
            .Append(Branch(BranchIds.Timeout, "timeout", unconnectedMeansStuck: true))
            .DistinctBy(x => x.Id)
            .ToList();

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        if (context.GetBoolean("capture", false))
            await context.GetScreenAsync(refresh: true);
        return context.GetString("branch") ?? "next";
    }
}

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

/// <summary>Declared only, no executor: a project using it must be refused.</summary>
public sealed class TestNoExecutorCommand : CommandDefinition
{
    public override string TypeId => "test.noExecutor";

    public override string DisplayName => "No executor";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    protected override IReadOnlyList<BranchDefinition> Branches => [new BranchDefinition { Id = "next", DisplayName = "next" }];
}
