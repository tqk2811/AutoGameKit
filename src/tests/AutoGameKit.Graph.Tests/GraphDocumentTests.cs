using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Enums;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Tests.Fakes;
using static AutoGameKit.Graph.Tests.Fakes.SampleProjects;

namespace AutoGameKit.Graph.Tests;

public class GraphDocumentTests
{
    private const string GiftModule = "Nhận quà";

    private static readonly EditAuthor Alice = EditAuthor.Human("alice");
    private static readonly EditAuthor Bot = EditAuthor.Agent("claude-code");

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private GraphDocument CreateDocument(ProjectModel? project = null)
        => new(project ?? DailyGift(), new GraphValidator(TestRegistry.Create()), timeProvider: _clock);

    /// <summary>Whole project as text: project.json plus every module file.</summary>
    private static string Dump(GraphDocument document) => document.Read(Dump);

    private static string Dump(ProjectModel project)
        => GraphJson.SerializeProject(project) + string.Concat(project.Modules.Values
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .Select(GraphJson.SerializeModule));

    public static TheoryData<string> EditNames => [.. EditFactories.Keys];

    // Every edit must be applied, undone and redone exactly.
    private static readonly Dictionary<string, Func<IGraphEdit>> EditFactories = new()
    {
        ["addNode"] = () => new AddNodeEdit(GiftModule, Node("", "test.tap")),
        ["removeNode"] = () => new RemoveNodeEdit(GiftModule, "find"),
        ["moveNode"] = () => new MoveNodeEdit(GiftModule, "tap", new NodePosition(10, 20)),
        ["setTitle"] = () => new SetNodeTitleEdit(GiftModule, "tap", "Chạm vào quà"),
        ["setParameter"] = () => new SetParameterEdit(GiftModule, "find", "threshold", 0.8),
        ["replaceParameter"] = () => new SetParameterEdit(GiftModule, "find", "template", "assets/other.png"),
        ["removeParameter"] = () => new SetParameterEdit(GiftModule, "find", "region", null),
        ["connect"] = () => new ConnectEdit(GiftModule, "find", BranchIds.Timeout, "none"),
        ["reconnect"] = () => new ConnectEdit(GiftModule, "find", BranchIds.NotFound, "ok"),
        ["disconnect"] = () => new DisconnectEdit(GiftModule, "find", BranchIds.Found),
        ["addModule"] = () => new AddModuleEdit(ModuleModel.Create("Đánh boss")),
        ["removeModule"] = () => new RemoveModuleEdit("Đăng nhập"),
        ["renameModule"] = () => new RenameModuleEdit(GiftModule, "Quà ngày"),
        ["updateModule"] = () => new UpdateModuleEdit(GiftModule, "mô tả", [BranchIds.Success, BranchIds.Failure, "noGift", "extra"]),
        ["addVariable"] = () => new SetVariableEdit(GiftModule, "count", new VariableDefinition { Name = "count", Type = VariableType.Integer }),
        ["replaceVariable"] = () => new SetVariableEdit(null, "giftCount", new VariableDefinition { Name = "giftCount", Type = VariableType.Number, Default = 1.5 }),
        ["removeVariable"] = () => new SetVariableEdit(null, "giftCount", null),
        ["setSetting"] = () => new SetSettingEdit("language", "vi"),
        ["removeSetting"] = () => new SetSettingEdit("resolution", null),
        ["composite"] = () => new CompositeEdit("Insert wait", [
            new AddNodeEdit(GiftModule, Node("wait", "test.tap")),
            new ConnectEdit(GiftModule, "tap", BranchIds.Next, "wait"),
            new ConnectEdit(GiftModule, "wait", BranchIds.Next, "ok"),
        ]),
    };

    [Theory]
    [MemberData(nameof(EditNames))]
    public void Edit_UndoRedo_RestoresExactState(string name)
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);

        EditResult done = document.Execute(EditFactories[name](), Alice);
        Assert.True(done.Applied, done.Error + string.Join("; ", done.RejectedBy));
        string after = Dump(document);
        Assert.NotEqual(before, after);

        Assert.True(document.Undo(Alice).Applied);
        Assert.Equal(before, Dump(document));

        Assert.True(document.Redo(Alice).Applied);
        Assert.Equal(after, Dump(document));

        Assert.True(document.Undo(Alice).Applied);
        Assert.Equal(before, Dump(document));
    }

    [Fact]
    public void Execute_RecordsAuthorTimeAndRaisesEvent()
    {
        GraphDocument document = CreateDocument();
        List<GraphChangedEventArgs> events = [];
        document.Changed += (_, e) => events.Add(e);

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(1, 1)), Bot);
        _clock.Advance(TimeSpan.FromMinutes(1));
        document.Undo(Alice);

        Assert.Equal(2, document.Revision);
        Assert.Collection(document.History,
            x =>
            {
                Assert.Equal((EditAction.Do, AuthorKind.Agent, "claude-code", 1L), (x.Action, x.Author.Kind, x.Author.Name, x.Revision));
                Assert.Equal(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero), x.Timestamp);
                Assert.Contains("Move node 'tap'", x.Description);
            },
            x =>
            {
                Assert.Equal((EditAction.Undo, AuthorKind.Human, 2L), (x.Action, x.Author.Kind, x.Revision));
                Assert.Equal(new DateTimeOffset(2026, 11, 28, 8, 1, 0, TimeSpan.Zero), x.Timestamp);
            });
        Assert.Equal([1L, 2L], events.Select(x => x.Revision));
    }

    [Fact]
    public void Execute_EdgeToMissingNode_IsRejected_AndChangesNothing()
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);
        int events = 0;
        document.Changed += (_, _) => events++;

        EditResult result = document.Execute(new ConnectEdit(GiftModule, "tap", BranchIds.Next, "ghost"), Bot);

        Assert.False(result.Applied);
        Assert.Contains(result.RejectedBy, x => x.Code == IssueCode.DanglingEdge);
        Assert.Equal(before, Dump(document));
        Assert.Equal(0, events);
        Assert.Empty(document.History);
        Assert.False(document.CanUndo);
    }

    [Theory]
    [InlineData("template", "42", IssueCode.InvalidParameterValue)]
    [InlineData("template", "\"../x.png\"", IssueCode.InvalidAssetPath)]
    public void Execute_BadParameterValue_IsRejected(string parameter, string json, IssueCode code)
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new SetParameterEdit(GiftModule, "find", parameter, JsonNode.Parse(json)), Bot);

        Assert.False(result.Applied);
        Assert.Equal(code, Assert.Single(result.RejectedBy).Code);
        Assert.Equal("assets/gift.png", document.Read(x => x.Modules[GiftModule].Graph.FindNode("find")!.Parameters["template"]!.GetValue<string>()));
    }

    [Fact]
    public void Execute_UnknownBranchAndUnknownType_AreRejected()
    {
        GraphDocument document = CreateDocument();

        Assert.False(document.Execute(new ConnectEdit(GiftModule, "tap", "maybe", "ok"), Bot).Applied);
        Assert.False(document.Execute(new AddNodeEdit(GiftModule, Node("x", "plugin.missing")), Bot).Applied);
        Assert.False(document.Execute(new AddNodeEdit(null, Node("x", "test.tap")), Bot).Applied);
    }

    [Fact]
    public void Execute_NonBlockingIssue_IsAppliedAndReported()
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new AddNodeEdit(GiftModule, Node("find2", "test.findImage")), Alice);

        Assert.True(result.Applied);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.MissingParameter && x.NodeId == "find2");
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.UnconnectedBranch && x.NodeId == "find2");
        Assert.Same(result.Report, document.Report);
    }

    [Fact]
    public void Execute_ExistingBlockingIssue_DoesNotBlockOtherEdits()
    {
        ProjectModel project = DailyGift();
        project.Modules[GiftModule].Graph.Nodes.Add(Node("old", "plugin.uninstalled"));
        GraphDocument document = CreateDocument(project);

        EditResult result = document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(5, 5)), Alice);

        Assert.True(result.Applied);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.UnknownCommandType);
    }

    [Fact]
    public void Execute_FailedPrecondition_ReturnsError()
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);

        EditResult result = document.Execute(new RemoveNodeEdit(GiftModule, "ghost"), Alice);

        Assert.False(result.Applied);
        Assert.Contains("ghost", result.Error);
        Assert.Equal(before, Dump(document));
        Assert.False(document.Execute(new AddModuleEdit(ModuleModel.Create("ĐĂNG NHẬP")), Alice).Applied);
        Assert.False(document.Execute(new DisconnectEdit(GiftModule, "find", BranchIds.Timeout), Alice).Applied);
        Assert.False(document.Execute(new RenameModuleEdit(GiftModule, "Đăng nhập"), Alice).Applied);
    }

    [Fact]
    public void Composite_PartFails_RevertsTheOthers()
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);

        EditResult result = document.Execute(new CompositeEdit("batch", [
            new MoveNodeEdit(GiftModule, "tap", new NodePosition(9, 9)),
            new AddNodeEdit(GiftModule, Node("n50", "test.tap")),
            new RemoveNodeEdit(GiftModule, "ghost"),
        ]), Bot);

        Assert.False(result.Applied);
        Assert.Equal(before, Dump(document));
    }

    [Fact]
    public void Composite_RemoveOutputTogetherWithItsEdge_IsAccepted()
    {
        GraphDocument document = CreateDocument();
        Assert.False(document.Execute(new UpdateModuleEdit(GiftModule, null, [BranchIds.Success, BranchIds.Failure]), Alice).Applied);

        EditResult result = document.Execute(new CompositeEdit("Drop noGift", [
            new DisconnectEdit(null, "gift", "noGift"),
            new SetParameterEdit(GiftModule, "none", "result", BranchIds.Failure),
            new UpdateModuleEdit(GiftModule, null, [BranchIds.Success, BranchIds.Failure]),
        ]), Alice);

        Assert.True(result.Applied, string.Join("; ", result.RejectedBy));
        Assert.Empty(result.Report.Issues);
    }

    [Fact]
    public void RenameModule_UpdatesCallers()
    {
        GraphDocument document = CreateDocument();

        Assert.True(document.Execute(new RenameModuleEdit("nhận QUÀ", "Quà ngày"), Alice).Applied);

        Assert.Equal("Quà ngày", document.Read(x => CallModuleCommand.GetModuleName(x.Graph.FindNode("gift")!)));
        Assert.Equal("Quà ngày", document.Read(x => x.Modules["quà ngày"].Name));
        Assert.Empty(document.Report.Issues);

        document.Undo(Alice);
        Assert.Equal(GiftModule, document.Read(x => CallModuleCommand.GetModuleName(x.Graph.FindNode("gift")!)));
        Assert.Equal(GiftModule, document.Read(x => x.Modules[GiftModule].Name));
    }

    [Fact]
    public void RemoveModule_KeepsCallers_ReportsModuleNotFound()
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new RemoveModuleEdit("Đăng nhập"), Alice);

        Assert.True(result.Applied);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.ModuleNotFound && x.NodeId == "login");
    }

    [Fact]
    public void AddNode_EmptyId_GetsFreshId_KeptOnRedo()
    {
        GraphDocument document = CreateDocument();
        AddNodeEdit first = new(GiftModule, Node("", "test.tap"));
        AddNodeEdit second = new(GiftModule, Node("", "test.tap"));

        document.Execute(first, Alice);
        document.Execute(second, Alice);
        document.Undo(Alice);
        document.Redo(Alice);

        Assert.Equal(("n1", "n2"), (first.NodeId, second.NodeId));
        Assert.NotNull(document.Read(x => x.Modules[GiftModule].Graph.FindNode("n2")));
    }

    [Fact]
    public void NewEdit_ClearsRedo()
    {
        GraphDocument document = CreateDocument();
        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(1, 1)), Alice);
        document.Undo(Alice);
        Assert.True(document.CanRedo);
        Assert.Equal("Move node 'tap' in module 'Nhận quà'", document.RedoDescription);

        document.Execute(new MoveNodeEdit(GiftModule, "find", new NodePosition(1, 1)), Alice);

        Assert.False(document.CanRedo);
        Assert.False(document.Redo(Alice).Applied);
    }

    [Fact]
    public void UndoRedo_WhenEmpty_ReturnError()
    {
        GraphDocument document = CreateDocument();

        Assert.False(document.Undo(Alice).Applied);
        Assert.False(document.Redo(Alice).Applied);
        Assert.Equal(0, document.Revision);
    }

    [Fact]
    public void Document_WorksOnItsOwnCopy()
    {
        ProjectModel project = DailyGift();
        GraphDocument document = CreateDocument(project);

        project.Modules.Clear();
        ProjectModel snapshot = document.Snapshot();
        snapshot.Graph.Nodes.Clear();

        Assert.Equal(2, document.Read(x => x.Modules.Count));
        Assert.Equal(4, document.Read(x => x.Graph.Nodes.Count));
    }

    [Fact]
    public void Save_TracksDirtyState_AndWritesFolder()
    {
        using TempDirectory temp = new();
        GraphDocument document = CreateDocument();
        Assert.False(document.IsDirty);

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(7, 8)), Alice);
        Assert.True(document.IsDirty);
        document.Save(new ProjectFolder(temp.Path));
        Assert.False(document.IsDirty);

        document.Undo(Alice);
        Assert.True(document.IsDirty);
        document.Redo(Alice);
        Assert.False(document.IsDirty);

        GraphDocument reopened = GraphDocument.Open(new ProjectFolder(temp.Path), TestRegistry.Create());
        Assert.Equal(new NodePosition(7, 8), reopened.Read(x => x.Modules[GiftModule].Graph.FindNode("tap")!.Position));
        // Opened from a folder: template files are checked, and assets/gift.png does not exist there.
        Assert.Contains(reopened.Report.Issues, x => x.Code == IssueCode.AssetNotFound);
    }

    [Fact]
    public void Save_WithoutFolder_Throws()
        => Assert.Throws<InvalidOperationException>(() => CreateDocument().Save());

    [Fact]
    public void ChangedHandler_CanReadAndEditDocument()
    {
        GraphDocument document = CreateDocument();
        int seenNodes = 0;
        document.Changed += (_, e) =>
        {
            seenNodes = document.Read(x => x.Modules[GiftModule].Graph.Nodes.Count);
            if (e.Record.Action == EditAction.Do && e.Revision == 1)
                document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "auto"), EditAuthor.System);
        };

        document.Execute(new AddNodeEdit(GiftModule, Node("", "test.tap")), Alice);

        Assert.Equal(6, seenNodes);
        Assert.Equal(2, document.Revision);
    }

    [Fact]
    public async Task Concurrent_EditorAndAgent_AllEditsApplied_ThenAllUndone()
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);
        int events = 0;
        document.Changed += (_, _) => Interlocked.Increment(ref events);
        const int threads = 8;
        const int perThread = 50;

        await Task.WhenAll(Enumerable.Range(0, threads).Select(t => Task.Run(() =>
        {
            EditAuthor author = t % 2 == 0 ? EditAuthor.Human($"user{t}") : EditAuthor.Agent($"agent{t}");
            for (int i = 0; i < perThread; i++)
            {
                AddNodeEdit add = new(GiftModule, Node("", "test.tap"));
                Assert.True(document.Execute(add, author).Applied);
                Assert.True(document.Execute(new MoveNodeEdit(GiftModule, add.NodeId, new NodePosition(t, i)), author).Applied);
                _ = document.Snapshot();
                _ = document.Report.Issues.Count;
            }
        }, TestContext.Current.CancellationToken)));

        Assert.Equal(threads * perThread * 2, Volatile.Read(ref events));
        Assert.Equal(threads * perThread * 2, document.Revision);
        List<string> ids = document.Read(x => x.Modules[GiftModule].Graph.Nodes.Select(n => n.Id).ToList());
        Assert.Equal(5 + threads * perThread, ids.Distinct().Count());

        await Task.WhenAll(Enumerable.Range(0, threads).Select(_ => Task.Run(() =>
        {
            while (document.Undo(Bot).Applied)
            {
            }
        }, TestContext.Current.CancellationToken)));

        Assert.Equal(before, Dump(document));
        Assert.Equal(threads * perThread * 4, document.History.Count);
    }

    [Fact]
    public async Task Concurrent_ReadersNeverSeeHalfAppliedEdit()
    {
        GraphDocument document = CreateDocument();
        using CancellationTokenSource stop = new();
        int bad = 0;

        Task reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                // A composite adds a node and its edge together: readers see both or neither.
                bool consistent = document.Read(x =>
                {
                    GraphModel graph = x.Modules[GiftModule].Graph;
                    return graph.Edges.All(e => graph.FindNode(e.From) is not null && graph.FindNode(e.To) is not null);
                });
                if (!consistent)
                    Interlocked.Increment(ref bad);
            }
        }, TestContext.Current.CancellationToken);

        for (int i = 0; i < 300; i++)
        {
            string id = $"w{i}";
            document.Execute(new CompositeEdit("add", [
                new AddNodeEdit(GiftModule, Node(id, "test.tap")),
                new ConnectEdit(GiftModule, id, BranchIds.Next, "ok"),
            ]), Bot);
            if (i % 3 == 0)
                document.Undo(Alice);
        }
        await stop.CancelAsync();
        await reader;

        Assert.Equal(0, bad);
    }
}
