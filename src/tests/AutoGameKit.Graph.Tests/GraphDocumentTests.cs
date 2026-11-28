using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Enums;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Enums;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Tests.Fakes;
using static AutoGameKit.Graph.Tests.Fakes.SampleProjects;

namespace AutoGameKit.Graph.Tests;

public class GraphDocumentTests
{
    private static readonly EditAuthor Alice = EditAuthor.Human("alice");
    private static readonly EditAuthor Bot = EditAuthor.Agent("claude-code");

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero));

    private GraphDocument CreateDocument(ProjectModel? project = null, GraphDocumentOptions? options = null)
        => new(project ?? DailyGift(), new GraphValidator(TestRegistry.Create()), timeProvider: _clock, options: options);

    /// <summary>Whole project as text: project.json plus every module file.</summary>
    private static string Dump(GraphDocument document) => Dump(document.Current.Project);

    private static string Dump(ProjectModel project)
        => GraphJson.SerializeProject(project) + string.Concat(project.Modules.Values
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .Select(GraphJson.SerializeModule));

    private static GraphModel GiftGraph(GraphDocument document) => document.Current.Project.Modules[GiftModule].Graph;

    public static TheoryData<string> EditNames => [.. EditFactories.Keys];

    // Every edit must be applied, undone and redone exactly.
    private static readonly Dictionary<string, Func<IGraphEdit>> EditFactories = new()
    {
        ["addNode"] = () => new AddNodeEdit(GiftModule, Node("", "test.tap")),
        ["removeNode"] = () => new RemoveNodeEdit(GiftModule, "find"),
        ["moveNode"] = () => new MoveNodeEdit(GiftModule, "tap", new NodePosition(10, 20)),
        ["setTitle"] = () => new SetNodeTitleEdit(GiftModule, "tap", "Chạm vào quà"),
        ["setParameter"] = () => new SetParameterEdit(GiftModule, "find", "threshold", JsonValues.From(0.8)),
        ["replaceParameter"] = () => new SetParameterEdit(GiftModule, "find", "template", JsonValues.From("assets/other.png")),
        ["removeParameter"] = () => new SetParameterEdit(GiftModule, "find", "region", null),
        ["connect"] = () => new ConnectEdit(GiftModule, "find", BranchIds.Timeout, "none"),
        ["reconnect"] = () => new ConnectEdit(GiftModule, "find", BranchIds.NotFound, "ok"),
        ["disconnect"] = () => new DisconnectEdit(GiftModule, "find", BranchIds.Found),
        ["addModule"] = () => new AddModuleEdit(ModuleModel.Create("Đánh boss")),
        ["removeModule"] = () => new RemoveModuleEdit(LoginModule),
        ["renameModule"] = () => new RenameModuleEdit(GiftModule, "Quà ngày"),
        ["renameModuleCase"] = () => new RenameModuleEdit(GiftModule, "NHẬN QUÀ"),
        ["updateModule"] = () => new UpdateModuleEdit(GiftModule, "mô tả", [BranchIds.Success, BranchIds.Failure, "noGift", "extra"]),
        ["addVariable"] = () => new SetVariableEdit(GiftModule, "count", new VariableDefinition { Name = "count", Type = VariableType.Integer }),
        ["replaceVariable"] = () => new SetVariableEdit(null, "giftCount", new VariableDefinition { Name = "giftCount", Type = VariableType.Number, Default = JsonValues.From(1.5) }),
        ["removeVariable"] = () => new SetVariableEdit(null, "giftCount", null),
        ["setSetting"] = () => new SetSettingEdit("language", JsonValues.From("vi")),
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
        Assert.True(done.Applied, done.Error);
        string after = Dump(document);
        Assert.NotEqual(before, after);

        AssertReportIsFresh(document);

        Assert.True(document.Undo(Alice).Applied);
        Assert.Equal(before, Dump(document));
        AssertReportIsFresh(document);

        Assert.True(document.Redo(Alice).Applied);
        Assert.Equal(after, Dump(document));
        AssertReportIsFresh(document);

        Assert.True(document.Undo(Alice).Applied);
        Assert.Equal(before, Dump(document));
    }

    // The report reused from the previous state must equal a validation from scratch.
    private static void AssertReportIsFresh(GraphDocument document)
        => Assert.Equal(
            new GraphValidator(document.Registry).Validate(document.Current.Project).Issues,
            document.Current.Report.Issues);

    [Theory]
    [MemberData(nameof(EditNames))]
    public void Edit_IsPure_SameInstanceGivesSameResultTwice(string name)
    {
        IGraphEdit edit = EditFactories[name]();
        ProjectModel project = DailyGift();
        string before = Dump(project);

        ProjectModel first = edit.Apply(project, new GraphEditContext(TestRegistry.Create()));
        ProjectModel second = edit.Apply(project, new GraphEditContext(TestRegistry.Create()));

        Assert.Equal(before, Dump(project));
        Assert.Equal(Dump(first), Dump(second));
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

        Assert.Equal(2, document.Current.Revision);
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
        Assert.Same(document.Current, events[^1].Snapshot);
    }

    [Fact]
    public void Execute_EdgeToMissingNode_FailsAndChangesNothing()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;
        int events = 0;
        document.Changed += (_, _) => events++;

        EditResult result = document.Execute(new ConnectEdit(GiftModule, "tap", BranchIds.Next, "ghost"), Bot);

        Assert.False(result.Applied);
        Assert.Contains("ghost", result.Error);
        Assert.Same(before, document.Current);
        Assert.Same(before, result.Snapshot);
        Assert.Equal(0, events);
        Assert.Empty(document.History);
        Assert.False(document.CanUndo);
    }

    [Theory]
    [InlineData("template", "42", IssueCode.InvalidParameterValue)]
    [InlineData("template", "\"../x.png\"", IssueCode.InvalidAssetPath)]
    public void Execute_BlockingIssue_IsCommittedAndReported(string parameter, string json, IssueCode code)
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new SetParameterEdit(GiftModule, "find", parameter, JsonValues.Parse(json)), Bot);

        Assert.True(result.Applied, result.Error);
        Assert.Equal(code, Assert.Single(result.IntroducedIssues).Code);
        Assert.True(document.Current.Report.HasBlocking);
        Assert.Equal(json, GiftGraph(document).FindNode("find")!.Parameters[parameter].GetRawText());
    }

    [Fact]
    public void Execute_UnknownBranchAndUnknownType_AreCommittedButBlockRunning()
    {
        GraphDocument document = CreateDocument();

        Assert.True(document.Execute(new ConnectEdit(GiftModule, "tap", "maybe", "ok"), Bot).Applied);
        Assert.True(document.Execute(new AddNodeEdit(GiftModule, Node("x", "plugin.missing")), Bot).Applied);
        Assert.True(document.Execute(new AddNodeEdit(null, Node("x", "test.tap")), Bot).Applied);

        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.UnknownBranch);
        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.UnknownCommandType);
        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.NodeNotAllowedHere);
        Assert.True(document.Current.Report.HasBlocking);
    }

    [Fact]
    public void Execute_NonBlockingIssue_IsAppliedAndReported()
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new AddNodeEdit(GiftModule, Node("find2", "test.findImage")), Alice);

        Assert.True(result.Applied);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.MissingParameter && x.NodeId == "find2");
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.UnconnectedBranch && x.NodeId == "find2");
        Assert.Same(result.Report, document.Current.Report);
        Assert.False(result.Report.HasBlocking);
    }

    [Fact]
    public void Execute_ExistingBlockingIssue_DoesNotBlockOtherEdits()
    {
        ProjectModel project = DailyGift().EditGraph(GiftModule, g => g.AddNodes(Node("old", "plugin.uninstalled")));
        GraphDocument document = CreateDocument(project);

        EditResult result = document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(5, 5)), Alice);

        Assert.True(result.Applied);
        Assert.Empty(result.IntroducedIssues);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.UnknownCommandType);
    }

    [Fact]
    public void Execute_UnrepresentableEdit_ReturnsError()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;

        EditResult result = document.Execute(new RemoveNodeEdit(GiftModule, "ghost"), Alice);

        Assert.False(result.Applied);
        Assert.Contains("ghost", result.Error);
        Assert.False(document.Execute(new AddModuleEdit(ModuleModel.Create("ĐĂNG NHẬP")), Alice).Applied);
        Assert.False(document.Execute(new AddModuleEdit(ModuleModel.Create("a/b")), Alice).Applied);
        Assert.False(document.Execute(new AddNodeEdit(GiftModule, Node("tap", "test.tap")), Alice).Applied);
        Assert.False(document.Execute(new ConnectEdit(GiftModule, "ghost", BranchIds.Next, "ok"), Alice).Applied);
        Assert.False(document.Execute(new DisconnectEdit(GiftModule, "find", BranchIds.Timeout), Alice).Applied);
        Assert.False(document.Execute(new RenameModuleEdit(GiftModule, LoginModule), Alice).Applied);
        Assert.False(document.Execute(new RenameModuleEdit(GiftModule, "CON"), Alice).Applied);
        Assert.Same(before, document.Current);
    }

    [Fact]
    public void Execute_EditThrowingOtherException_Propagates_AndDocumentStaysUsable()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;

        Assert.Throws<InvalidCastException>(() => document.Execute(new ThrowingEdit(), Alice));

        Assert.Same(before, document.Current);
        Assert.True(document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(3, 3)), Alice).Applied);
    }

    [Fact]
    public void Composite_PartFails_CommitsNothing()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;

        EditResult result = document.Execute(new CompositeEdit("batch", [
            new MoveNodeEdit(GiftModule, "tap", new NodePosition(9, 9)),
            new AddNodeEdit(GiftModule, Node("n50", "test.tap")),
            new RemoveNodeEdit(GiftModule, "ghost"),
        ]), Bot);

        Assert.False(result.Applied);
        Assert.Same(before, document.Current);
    }

    [Fact]
    public void Composite_RemoveOutputTogetherWithItsEdge_LeavesNoIssue()
    {
        GraphDocument document = CreateDocument();
        EditResult alone = document.Execute(new UpdateModuleEdit(GiftModule, null, [BranchIds.Success, BranchIds.Failure]), Alice);
        Assert.True(alone.Applied);
        Assert.Contains(alone.IntroducedIssues, x => x.Code == IssueCode.UnknownBranch);
        document.Undo(Alice);

        EditResult result = document.Execute(new CompositeEdit("Drop noGift", [
            new DisconnectEdit(null, "gift", "noGift"),
            new SetParameterEdit(GiftModule, "none", "result", JsonValues.From(BranchIds.Failure)),
            new UpdateModuleEdit(GiftModule, null, [BranchIds.Success, BranchIds.Failure]),
        ]), Alice);

        Assert.True(result.Applied, result.Error);
        Assert.Empty(result.Report.Issues);
    }

    [Fact]
    public void RenameModule_UpdatesCallers()
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new RenameModuleEdit("nhận QUÀ", "Quà ngày"), Alice);

        Assert.True(result.Applied);
        Assert.Empty(result.Warnings);
        Assert.Equal("Quà ngày", CallModuleCommand.GetModuleName(document.Current.Project.Graph.FindNode("gift")!));
        Assert.Equal("Quà ngày", document.Current.Project.Modules["quà ngày"].Name);
        Assert.Empty(document.Current.Report.Issues);

        document.Undo(Alice);
        Assert.Equal(GiftModule, CallModuleCommand.GetModuleName(document.Current.Project.Graph.FindNode("gift")!));
        Assert.Equal(GiftModule, document.Current.Project.Modules[GiftModule].Name);
    }

    [Fact]
    public void RenameModule_NodeOfUnregisteredType_IsLeftAndWarned()
    {
        ProjectModel project = DailyGift().EditGraph(LoginModule, g => g.AddNodes(
            Node("call", "plugin.callLater", ("target", GiftModule)),
            Node("other", "plugin.callLater", ("target", "something else"))));
        GraphDocument document = CreateDocument(project);

        EditResult result = document.Execute(new RenameModuleEdit(GiftModule, "Quà ngày"), Alice);

        Assert.True(result.Applied);
        string warning = Assert.Single(result.Warnings);
        Assert.Contains("'call'", warning);
        Assert.Contains("plugin.callLater", warning);
        Assert.Equal(GiftModule, document.Current.Project.Modules[LoginModule].Graph.FindNode("call")!.GetString("target"));
    }

    [Fact]
    public void RemoveModule_KeepsCallers_ReportsModuleNotFound()
    {
        GraphDocument document = CreateDocument();

        EditResult result = document.Execute(new RemoveModuleEdit(LoginModule), Alice);

        Assert.True(result.Applied);
        Assert.Contains(result.Report.Issues, x => x.Code == IssueCode.ModuleNotFound && x.NodeId == "login");
    }

    [Fact]
    public void AddNode_EmptyId_GetsFreshId_ReportedInResult_KeptOnRedo()
    {
        GraphDocument document = CreateDocument();
        AddNodeEdit edit = new(GiftModule, Node("", "test.tap"));

        EditResult first = document.Execute(edit, Alice);
        EditResult second = document.Execute(edit, Alice);
        document.Undo(Alice);
        document.Redo(Alice);

        Assert.Equal(new NodeReference(GiftModule, "n1"), Assert.Single(first.AddedNodes));
        Assert.Equal(new NodeReference(GiftModule, "n2"), Assert.Single(second.AddedNodes));
        Assert.NotNull(GiftGraph(document).FindNode("n2"));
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
        Assert.Equal(0, document.Current.Revision);
    }

    [Fact]
    public void Snapshot_StaysAsItWas_AndSharesUnchangedParts()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(7, 7)), Alice);

        Assert.Equal(new NodePosition(0, 0), before.Project.Modules[GiftModule].Graph.FindNode("tap")!.Position);
        Assert.Equal(0, before.Revision);
        Assert.Same(before.Project.Modules[LoginModule], document.Current.Project.Modules[LoginModule]);
        Assert.Same(before.Project.Graph, document.Current.Project.Graph);
    }

    [Fact]
    public void MoveNode_Drag_MergesIntoOneUndoStep()
    {
        GraphDocument document = CreateDocument();
        string before = Dump(document);

        for (int i = 1; i <= 20; i++)
        {
            document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(i, i)), Alice);
            _clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Equal(1, document.UndoCount);
        Assert.Equal(20, document.History.Count);
        Assert.Equal(new NodePosition(20, 20), GiftGraph(document).FindNode("tap")!.Position);
        document.Undo(Alice);
        Assert.Equal(before, Dump(document));
    }

    [Fact]
    public void MoveNode_NotMerged_AfterPause_OtherNode_OrOtherAuthor()
    {
        GraphDocument document = CreateDocument();

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(1, 1)), Alice);
        _clock.Advance(TimeSpan.FromSeconds(5));
        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(2, 2)), Alice);
        document.Execute(new MoveNodeEdit(GiftModule, "find", new NodePosition(2, 2)), Alice);
        document.Execute(new MoveNodeEdit(GiftModule, "find", new NodePosition(3, 3)), Bot);

        Assert.Equal(4, document.UndoCount);
    }

    [Fact]
    public void MoveNode_MergeDisabled_KeepsEveryStep()
    {
        GraphDocument document = CreateDocument(options: new GraphDocumentOptions { MoveMergeWindow = TimeSpan.Zero });

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(1, 1)), Alice);
        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(2, 2)), Alice);

        Assert.Equal(2, document.UndoCount);
    }

    [Fact]
    public void Undo_IsLimited_OldestStepsDropped()
    {
        GraphDocument document = CreateDocument(options: new GraphDocumentOptions { MaxUndoCount = 3 });

        for (int i = 0; i < 5; i++)
            document.Execute(new SetNodeTitleEdit(GiftModule, "tap", $"t{i}"), Alice);

        Assert.Equal(3, document.UndoCount);
        while (document.Undo(Alice).Applied)
        {
        }
        // Back to the state after the second edit, the oldest one still kept.
        Assert.Equal("t1", GiftGraph(document).FindNode("tap")!.Title);
        Assert.Equal(8, document.Current.Revision);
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
        Assert.Equal(new NodePosition(7, 8), GiftGraph(reopened).FindNode("tap")!.Position);
        // Opened from a folder: template files are checked, and assets/gift.png does not exist there.
        Assert.Contains(reopened.Current.Report.Issues, x => x.Code == IssueCode.AssetNotFound);
    }

    [Fact]
    public void Save_EditDuringSave_StaysDirty()
    {
        using TempDirectory temp = new();
        GraphDocument document = CreateDocument();
        document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "a"), Alice);
        ProjectFolder folder = new(temp.Path);

        document.Save(folder);
        document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "b"), Alice);

        Assert.True(document.IsDirty);
        Assert.Equal("a", folder.Load().Modules[GiftModule].Graph.FindNode("tap")!.Title);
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
            seenNodes = GiftGraph(document).Nodes.Length;
            if (e.Record?.Action == EditAction.Do && e.Revision == 1)
                document.Execute(new SetNodeTitleEdit(GiftModule, "tap", "auto"), EditAuthor.System);
        };

        document.Execute(new AddNodeEdit(GiftModule, Node("", "test.tap")), Alice);

        Assert.Equal(6, seenNodes);
        Assert.Equal(2, document.Current.Revision);
    }

    [Fact]
    public void ChangedHandler_Throwing_DoesNotFailTheEdit_OtherHandlersStillRun()
    {
        GraphDocument document = CreateDocument();
        List<Exception> failures = [];
        int laterHandlerCalls = 0;
        document.Changed += (_, _) => throw new InvalidOperationException("broken view");
        document.Changed += (_, _) => laterHandlerCalls++;
        document.HandlerFailed += (_, e) => failures.Add(e.Exception);
        document.HandlerFailed += (_, _) => throw new InvalidOperationException("broken logger");

        EditResult result = document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(1, 2)), Alice);
        EditResult undo = document.Undo(Alice);

        Assert.True(result.Applied);
        Assert.True(undo.Applied);
        Assert.Equal(2, laterHandlerCalls);
        Assert.Equal(["broken view", "broken view"], failures.Select(x => x.Message));
    }

    [Fact]
    public void Revalidate_PicksUpNewTemplateFiles()
    {
        using TempDirectory temp = new();
        new ProjectFolder(temp.Path).Save(DailyGift());
        GraphDocument document = GraphDocument.Open(new ProjectFolder(temp.Path), TestRegistry.Create());
        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.AssetNotFound);
        File.WriteAllBytes(Path.Combine(temp.Path, "assets", "gift.png"), [1]);
        GraphChangedEventArgs? change = null;
        document.Changed += (_, e) => change = e;

        ProjectSnapshot snapshot = document.Revalidate();

        Assert.Empty(snapshot.Report.Issues);
        Assert.Equal(1, snapshot.Revision);
        Assert.Null(change!.Record);
        Assert.Empty(document.History);
    }

    [Fact]
    public void PluginRegisteredLater_DocumentRevalidates()
    {
        CommandRegistry registry = CommandRegistry.CreateDefault();
        registry.Register(new FindImageTestCommand());
        registry.Register(new TapTestCommand());
        ProjectModel project = DailyGift().EditGraph(GiftModule, g => g
            .RemoveEdges(x => x.From == "tap")
            .AddNodes(Node("set", "vendor.late"))
            .AddEdges(Edge("tap", BranchIds.Next, "set")));
        using GraphDocument document = new(project, new GraphValidator(registry));
        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.UnknownCommandType);
        int changes = 0;
        document.Changed += (_, _) => changes++;

        registry.Register(new ConfiguredTestCommand("vendor.late"));

        Assert.DoesNotContain(document.Current.Report.Issues, x => x.Code == IssueCode.UnknownCommandType);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Dispose_StopsListeningToTheRegistry()
    {
        CommandRegistry registry = TestRegistry.Create();
        GraphDocument document = new(DailyGift(), new GraphValidator(registry));
        document.Dispose();
        long revision = document.Current.Revision;

        registry.Register(new ConfiguredTestCommand("vendor.after"));

        Assert.Equal(revision, document.Current.Revision);
    }

    [Fact]
    public async Task Concurrent_EditorAndAgent_AllEditsApplied_ThenAllUndone()
    {
        GraphDocument document = CreateDocument(options: new GraphDocumentOptions { MaxUndoCount = 10_000, MaxHistoryCount = 10_000 });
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
                EditResult add = document.Execute(new AddNodeEdit(GiftModule, Node("", "test.tap")), author);
                Assert.True(add.Applied);
                string id = Assert.Single(add.AddedNodes).NodeId;
                Assert.True(document.Execute(new SetNodeTitleEdit(GiftModule, id, $"{t}/{i}"), author).Applied);
                _ = document.Current.Report.Issues.Count;
            }
        }, TestContext.Current.CancellationToken)));

        Assert.Equal(threads * perThread * 2, Volatile.Read(ref events));
        Assert.Equal(threads * perThread * 2, document.Current.Revision);
        List<string> ids = GiftGraph(document).Nodes.Select(n => n.Id).ToList();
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
                GraphModel graph = GiftGraph(document);
                if (!graph.Edges.All(e => graph.FindNode(e.From) is not null && graph.FindNode(e.To) is not null))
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

    private sealed class ThrowingEdit : IGraphEdit
    {
        public string Description => "throws";

        public ProjectModel Apply(ProjectModel project, GraphEditContext context) => throw new InvalidCastException("bug");
    }

    [Fact]
    public void ThrowingPlugin_ExecuteUndoRedoRevalidate_DoNotThrow()
    {
        CommandRegistry registry = TestRegistry.Create();
        registry.Register(new ThrowingTestCommand("vendor.bug", inBranches: false));
        registry.Register(new ThrowingTestCommand("vendor.bug2", inBranches: true));
        using GraphDocument document = new(DailyGift(), new GraphValidator(registry));

        EditResult added = document.Execute(new AddNodeEdit(GiftModule, Node("bug", "vendor.bug")), Alice);
        EditResult added2 = document.Execute(new AddNodeEdit(GiftModule, Node("bug2", "vendor.bug2")), Alice);

        Assert.True(added.Applied);
        Assert.True(added2.Applied);
        Assert.Equal(2, document.Current.Report.Issues.Count(x => x.Code == IssueCode.CommandValidationFailed));
        Assert.True(document.Current.Report.HasBlocking);
        Assert.True(document.Undo(Alice).Applied);
        Assert.True(document.Redo(Alice).Applied);
        Assert.Equal(2, document.Revalidate().Report.Issues.Count(x => x.Code == IssueCode.CommandValidationFailed));
    }

    [Fact]
    public void Execute_EditThatChangesNothing_IsAppliedWithoutRevisionUndoOrEvent()
    {
        GraphDocument document = CreateDocument();
        ProjectSnapshot before = document.Current;
        int events = 0;
        document.Changed += (_, _) => events++;
        NodePosition same = GiftGraph(document).FindNode("tap")!.Position;

        EditResult result = document.Execute(new MoveNodeEdit(GiftModule, "tap", same), Alice);

        Assert.True(result.Applied);
        Assert.Null(result.Record);
        Assert.Same(before, document.Current);
        Assert.False(document.CanUndo);
        Assert.Empty(document.History);
        Assert.False(document.IsDirty);
        Assert.Equal(0, events);
    }

    [Fact]
    public void Execute_MoveBackToTheOriginalPlace_DropsTheUndoStep()
    {
        GraphDocument document = CreateDocument();
        NodePosition origin = GiftGraph(document).FindNode("tap")!.Position;

        document.Execute(new MoveNodeEdit(GiftModule, "tap", new NodePosition(30, 30)), Alice);
        Assert.Equal(1, document.UndoCount);
        document.Execute(new MoveNodeEdit(GiftModule, "tap", origin), Alice);

        Assert.Equal(0, document.UndoCount);
        Assert.False(document.CanUndo);
        Assert.Equal(origin, GiftGraph(document).FindNode("tap")!.Position);
        Assert.Equal(2, document.History.Count);
    }

    [Fact]
    public void History_KeepsOnlyTheNewestLines()
    {
        GraphDocument document = CreateDocument(options: new GraphDocumentOptions { MaxHistoryCount = 3 });

        for (int i = 0; i < 5; i++)
            document.Execute(new SetNodeTitleEdit(GiftModule, "tap", $"t{i}"), Alice);

        Assert.Equal([3L, 4L, 5L], document.History.Select(x => x.Revision));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateDocument(options: new GraphDocumentOptions { MaxHistoryCount = 0 }));
    }

    [Fact]
    public async Task Changed_IsRaisedInRevisionOrder_EvenWithConcurrentWriters()
    {
        GraphDocument document = CreateDocument();
        List<long> seen = [];
        document.Changed += (_, e) =>
        {
            lock (seen)
                seen.Add(e.Revision);
        };

        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (int i = 0; i < 40; i++)
            {
                document.Execute(new SetNodeTitleEdit(GiftModule, "tap", $"{t}/{i}"), Alice);
                if (i % 10 == 0)
                    document.Revalidate();
            }
        }, TestContext.Current.CancellationToken)));

        Assert.Equal(seen.Count, document.Current.Revision);
        Assert.Equal(Enumerable.Range(1, seen.Count).Select(x => (long)x), seen);
    }

    [Fact]
    public void Save_ToAnotherFolder_ChecksTemplatesAgainstTheNewFolder()
    {
        using TempDirectory withAsset = new();
        using TempDirectory withoutAsset = new();
        new ProjectFolder(withAsset.Path).Save(DailyGift());
        Directory.CreateDirectory(Path.Combine(withAsset.Path, "assets"));
        File.WriteAllBytes(Path.Combine(withAsset.Path, "assets", "gift.png"), [1]);
        GraphDocument document = GraphDocument.Open(new ProjectFolder(withAsset.Path), TestRegistry.Create());
        Assert.DoesNotContain(document.Current.Report.Issues, x => x.Code == IssueCode.AssetNotFound);
        GraphChangedEventArgs? change = null;
        document.Changed += (_, e) => change = e;

        ProjectFolder other = new(withoutAsset.Path);
        document.Save(other);

        Assert.Same(other, document.Folder);
        Assert.Contains(document.Current.Report.Issues, x => x.Code == IssueCode.AssetNotFound);
        Assert.Null(change!.Record);
        Assert.False(document.IsDirty);

        File.WriteAllBytes(Path.Combine(withoutAsset.Path, "assets", "gift.png"), [1]);
        Assert.DoesNotContain(document.Revalidate().Report.Issues, x => x.Code == IssueCode.AssetNotFound);
    }
}
