using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Tests.Fakes;

namespace AutoGameKit.Graph.Tests;

public class CommandRegistryTests
{
    [Fact]
    public void CreateDefault_HasFlowCommands()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();

        Assert.Equal(
            [CallModuleCommand.Id, EntryCommand.Id, ReturnCommand.Id],
            registry.Definitions.Select(x => x.TypeId));
        Assert.Equal(CommandRole.Entry, registry.Get(EntryCommand.Id).Role);
        Assert.Equal(CommandRole.Terminal, registry.Get(ReturnCommand.Id).Role);
    }

    [Fact]
    public void RegisterAssembly_FindsPluginCommands_SkipsThoseNeedingArguments()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();

        int count = registry.RegisterAssembly(typeof(FindImageTestCommand).Assembly);

        Assert.Equal(3, count);
        Assert.True(registry.Contains("test.findImage"));
        Assert.True(registry.Contains("test.tap"));
        Assert.True(registry.Contains("test.setVariable"));
        Assert.False(registry.Definitions.OfType<ConfiguredTestCommand>().Any());
    }

    [Fact]
    public void RegisterAssembly_Twice_IsIgnored()
    {
        CommandRegistry registry = TestRegistry.Create();

        registry.RegisterAssembly(typeof(FindImageTestCommand).Assembly);

        Assert.Equal(6, registry.Definitions.Count);
    }

    [Fact]
    public void Register_OtherTypeWithTakenId_Throws()
    {
        CommandRegistry registry = TestRegistry.Create();

        Assert.Throws<InvalidOperationException>(() => registry.Register(new ConfiguredTestCommand("test.tap")));
    }

    [Fact]
    public void Register_ManualDefinition()
    {
        CommandRegistry registry = new();

        registry.Register(new ConfiguredTestCommand("vendor.cmd"));

        Assert.Equal("vendor.cmd", registry.Get("vendor.cmd").TypeId);
        Assert.Throws<KeyNotFoundException>(() => registry.Get("missing"));
        Assert.False(registry.TryGet("missing", out _));
    }

    [Fact]
    public void Register_RejectsBadDefinitions()
    {
        CommandRegistry registry = new();

        Assert.Throws<ArgumentException>(() => registry.Register(new ConfiguredTestCommand(" ")));
        Assert.Throws<ArgumentException>(() => registry.Register(new BadEnumCommand()));
    }

    [Fact]
    public void CallModule_BranchesAreModuleOutputsPlusStuck()
    {
        ProjectModel project = SampleProjects.DailyGift();
        GraphNode node = project.Graph.FindNode("gift")!;

        IReadOnlyList<BranchDefinition>? branches = new CallModuleCommand().GetBranches(node, project);

        Assert.NotNull(branches);
        Assert.Equal([BranchIds.Success, BranchIds.Failure, "noGift", BranchIds.Stuck], branches.Select(x => x.Id));
        Assert.True(branches.Single(x => x.Id == BranchIds.Stuck).UnconnectedMeansStuck);
    }

    [Fact]
    public void CallModule_UnknownModule_BranchesUnknown()
    {
        ProjectModel project = SampleProjects.DailyGift();
        GraphNode node = SampleProjects.Node("x", CallModuleCommand.Id, ("module", "missing"));

        Assert.Null(new CallModuleCommand().GetBranches(node, project));
    }

    [Fact]
    public void DefinitionsChanged_RaisedOncePerAddition_NotForRepeats()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();
        int raised = 0;
        registry.DefinitionsChanged += (_, _) => raised++;

        registry.RegisterAssembly(typeof(FindImageTestCommand).Assembly);
        registry.RegisterAssembly(typeof(FindImageTestCommand).Assembly);
        registry.Register(new ConfiguredTestCommand("vendor.x"));
        registry.Register(new ConfiguredTestCommand("vendor.x"));

        Assert.Equal(2, raised);
    }

    [Fact]
    public void DefinitionsChanged_ThrowingHandler_OthersStillRun_DefinitionKept()
    {
        CommandRegistry registry = new();
        int later = 0;
        registry.DefinitionsChanged += (_, _) => throw new InvalidOperationException("bad");
        registry.DefinitionsChanged += (_, _) => later++;

        Assert.Throws<AggregateException>(() => registry.Register(new ConfiguredTestCommand("vendor.y")));

        Assert.Equal(1, later);
        Assert.True(registry.Contains("vendor.y"));
    }

    [Fact]
    public void Registry_ConcurrentRegisterAndRead()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();

        Parallel.For(0, 200, i =>
        {
            registry.Register(new ConfiguredTestCommand($"vendor.c{i}"));
            _ = registry.Definitions.Count;
        });

        Assert.Equal(203, registry.Definitions.Count);
    }

    private sealed class BadEnumCommand : CommandDefinition
    {
        public override string TypeId => "bad.enum";

        public override string DisplayName => "bad";

        public override string Group => "bad";

        public override IReadOnlyList<ParameterDefinition> Parameters { get; } =
            [new() { Name = "e", DisplayName = "e", Kind = ParameterKind.Enum }];
    }

    [Fact]
    public void RegisterAssembly_FailureOfOneDefinition_RaisesEventForTheRestAndRethrowsTheOriginalError()
    {
        // flow.entry is taken by another type, so the scan of the Graph assembly fails after callModule is added.
        CommandRegistry registry = new();
        registry.Register(new ConfiguredTestCommand(EntryCommand.Id));
        int raised = 0;
        registry.DefinitionsChanged += (_, _) => raised++;

        Assert.Throws<InvalidOperationException>(() => registry.RegisterAssembly(typeof(CommandRegistry).Assembly));

        Assert.Equal(1, raised);
        Assert.True(registry.Contains(CallModuleCommand.Id));
    }

    [Fact]
    public void RegisterAssembly_FailureAndFailingHandler_ReportBothInOneAggregate()
    {
        CommandRegistry registry = new();
        registry.Register(new ConfiguredTestCommand(EntryCommand.Id));
        registry.DefinitionsChanged += (_, _) => throw new FormatException("handler");

        AggregateException error = Assert.Throws<AggregateException>(() => registry.RegisterAssembly(typeof(CommandRegistry).Assembly));

        Assert.Contains(error.InnerExceptions, x => x is InvalidOperationException);
        Assert.Contains(error.InnerExceptions, x => x is FormatException);
    }
}
