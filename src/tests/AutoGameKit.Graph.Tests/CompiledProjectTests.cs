using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Tests.Fakes;
using static AutoGameKit.Graph.Tests.Fakes.SampleProjects;

namespace AutoGameKit.Graph.Tests;

public class CompiledProjectTests
{
    private static GraphDocument CreateDocument() => new(DailyGift(), new GraphValidator(TestRegistry.Create()));

    [Fact]
    public void Compile_IndexesNodesEdgesAndEntries()
    {
        GraphDocument document = CreateDocument();

        CompiledProject compiled = CompiledProject.Compile(document.Current, document.Registry);

        Assert.Equal(0, compiled.Revision);
        Assert.Equal("start", compiled.Graph.EntryNodeId);
        Assert.True(compiled.Graph.TryGetNext("login", BranchIds.Stuck, out string? next));
        Assert.Equal("end", next);
        CompiledGraph gift = compiled.Modules["NHẬN QUÀ"];
        Assert.Equal(GiftModule, gift.Module);
        Assert.Equal("in", gift.EntryNodeId);
        Assert.True(gift.TryGetNext("find", BranchIds.Found, out next));
        Assert.Equal("tap", next);
        Assert.False(gift.TryGetNext("find", BranchIds.Timeout, out _));
        Assert.Equal("test.findImage", gift.Nodes["find"].Node.Type);
    }

    [Fact]
    public void Compile_KeepsTheSnapshotRevision_WhileTheDocumentMovesOn()
    {
        GraphDocument document = CreateDocument();
        document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "a"), EditAuthor.System);
        CompiledProject compiled = CompiledProject.Compile(document.Current, document.Registry);

        document.Execute(new RemoveNodeEdit(GiftModule, "tap"), EditAuthor.System);

        Assert.Equal(1, compiled.Revision);
        Assert.Equal("a", compiled.Modules[GiftModule].Nodes["tap"].Node.Title);
    }

    [Fact]
    public void Compile_SnapshotWithBlockingIssue_Throws()
    {
        GraphDocument document = CreateDocument();
        document.Execute(new AddNodeEdit(GiftModule, Node("x", "plugin.missing")), EditAuthor.System);

        Assert.Throws<InvalidOperationException>(() => CompiledProject.Compile(document.Current, document.Registry));
    }

    [Fact]
    public void Compile_NodesCarryDefinitionDefaultsAndCalledModule()
    {
        GraphDocument document = CreateDocument();

        CompiledProject compiled = CompiledProject.Compile(document.Current, document.Registry);

        CompiledNode find = compiled.Modules[GiftModule].Nodes["find"];
        Assert.Same(document.Registry.Get("test.findImage"), find.Definition);
        Assert.Equal(0.9, find.Parameters["threshold"].GetDouble());
        Assert.Equal(5000, find.Parameters["timeoutMs"].GetInt32());
        Assert.Equal("assets/gift.png", find.Parameters["template"].GetString());
        Assert.False(find.Parameters.ContainsKey("mode"));
        Assert.Null(find.CalledModule);
        Assert.Same(compiled.Modules[GiftModule], compiled.Graph.Nodes["gift"].CalledModule);
        Assert.Same(compiled.Modules[LoginModule], compiled.Graph.Nodes["login"].CalledModule);
    }

    [Fact]
    public void Compile_ModulesCallingEachOther_AreLinked()
    {
        ProjectModel project = DailyGift()
            .EditGraph(LoginModule, g => g.AddNodes(Node("again", "flow.callModule", ("module", GiftModule))))
            .EditGraph(GiftModule, g => g.AddNodes(Node("back", "flow.callModule", ("module", LoginModule))));
        GraphDocument document = new(project, new GraphValidator(TestRegistry.Create()));

        CompiledProject compiled = CompiledProject.Compile(document.Current, document.Registry);

        Assert.Same(compiled.Modules[GiftModule], compiled.Modules[LoginModule].Nodes["again"].CalledModule);
        Assert.Same(compiled.Modules[LoginModule], compiled.Modules[GiftModule].Nodes["back"].CalledModule);
    }

    [Fact]
    public void Compile_SnapshotValidatedWithAnotherRegistry_IsValidatedAgainWithTheGivenOne()
    {
        GraphDocument document = CreateDocument();
        Assert.False(document.Current.Report.HasBlocking);

        // The snapshot is clean for the registry that made it, but the one running it lacks the plugin commands.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => CompiledProject.Compile(document.Current, CommandRegistry.CreateDefault()));

        Assert.Contains("is not registered", error.Message);
    }
}
