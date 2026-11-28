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
        Assert.Equal("test.findImage", gift.Nodes["find"].Type);
    }

    [Fact]
    public void Compile_KeepsTheSnapshotRevision_WhileTheDocumentMovesOn()
    {
        GraphDocument document = CreateDocument();
        document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "a"), EditAuthor.System);
        CompiledProject compiled = CompiledProject.Compile(document.Current, document.Registry);

        document.Execute(new RemoveNodeEdit(GiftModule, "tap"), EditAuthor.System);

        Assert.Equal(1, compiled.Revision);
        Assert.Equal("a", compiled.Modules[GiftModule].Nodes["tap"].Title);
    }

    [Fact]
    public void Compile_SnapshotWithBlockingIssue_Throws()
    {
        GraphDocument document = CreateDocument();
        document.Execute(new AddNodeEdit(GiftModule, Node("x", "plugin.missing")), EditAuthor.System);

        Assert.Throws<InvalidOperationException>(() => CompiledProject.Compile(document.Current, document.Registry));
    }
}
