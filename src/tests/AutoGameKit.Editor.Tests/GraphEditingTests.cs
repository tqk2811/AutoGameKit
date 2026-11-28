using System.Windows;
using AutoGameKit.Editor.Tests.Fakes;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Runtime.Commands.Control;

namespace AutoGameKit.Editor.Tests;

public sealed class GraphEditingTests
{
    [Fact]
    public void NewProject_CreatesFoldersAndShowsEntryNode()
    {
        using EditorFixture fixture = new();

        Assert.True(File.Exists(Path.Combine(fixture.Directory, ProjectFolder.ProjectFileName)));
        Assert.True(Directory.Exists(Path.Combine(fixture.Directory, ProjectFolder.AssetsDirectoryName)));
        Assert.True(Directory.Exists(Path.Combine(fixture.Directory, ProjectFolder.CropsDirectoryName)));
        Assert.Null(fixture.Main.CurrentModule);
        NodeViewModel start = Assert.Single(fixture.Graph.Nodes);
        Assert.Equal(EntryCommand.Id, start.Model.Type);
        Assert.Empty(start.Input);
        Assert.Equal(BranchIds.Next, Assert.Single(start.Output).Branch);
        Assert.Contains(fixture.Main.Palette, x => x.TypeId == CallModuleCommand.Id);
        Assert.DoesNotContain(fixture.Main.Palette, x => x.TypeId == "action.tap");
    }

    [Fact]
    public void AddModule_ThenDoubleClick_OpensModuleAndBreadcrumbGoesBack()
    {
        using EditorFixture fixture = new();
        fixture.Dialogs.Texts.Enqueue("Login");

        fixture.Main.AddModuleCommand.Execute(null);

        NodeViewModel call = Assert.Single(fixture.Graph.Nodes, x => x.Model.Type == CallModuleCommand.Id);
        Assert.Equal("Login", call.CalledModule);
        Assert.Contains(call.Output, x => x.Branch == BranchIds.Success);

        fixture.Graph.OpenNodeCommand.Execute(call);
        Assert.Equal("Login", fixture.Main.CurrentModule);
        Assert.Equal(["Test project", "Login"], fixture.Main.Breadcrumbs.Select(x => x.Title));
        Assert.Contains(fixture.Main.Palette, x => x.TypeId == "action.tap");

        fixture.Main.NavigateToCommand.Execute(fixture.Main.Breadcrumbs[0]);
        Assert.Null(fixture.Main.CurrentModule);
    }

    [Fact]
    public void AddConnectMoveDelete_AreUndoableOneStepEach()
    {
        using EditorFixture fixture = new();
        GraphViewModel graph = fixture.Graph;
        NodeViewModel start = graph.Nodes[0];

        CommandItemViewModel wait = fixture.Main.Palette.First(x => x.TypeId == WaitCommand.Id);
        fixture.Main.AddNode(wait, new Point(200, 40));
        NodeViewModel waitNode = Assert.Single(graph.Nodes, x => x.Model.Type == WaitCommand.Id);
        Assert.True(waitNode.IsSelected);
        Assert.Equal(new Point(200, 40), waitNode.Location);

        graph.ConnectCommand.Execute(Tuple.Create<object, object>(start.Output[0], waitNode.Input[0]));
        ConnectionViewModel connection = Assert.Single(graph.Connections);
        Assert.Equal("start", connection.Source.Node.Id);
        Assert.True(start.Output[0].IsConnected);

        waitNode.Location = new Point(300, 90);
        graph.CommitMovesCommand.Execute(null);
        Assert.Equal(new NodePosition(300, 90), fixture.Session.RequireDocument().Current.Project.Graph.FindNode(waitNode.Id)!.Position);

        graph.Select(waitNode);
        graph.DeleteSelection();
        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Connections);

        fixture.Main.UndoCommand.Execute(null);
        NodeViewModel restored = Assert.Single(graph.Nodes, x => x.Id == waitNode.Id);
        Assert.Equal(new Point(300, 90), restored.Location);
        Assert.Single(graph.Connections);

        fixture.Main.UndoCommand.Execute(null);
        Assert.Equal(new Point(200, 40), graph.FindNode(waitNode.Id)!.Location);

        fixture.Main.UndoCommand.Execute(null);
        Assert.Empty(graph.Connections);

        fixture.Main.RedoCommand.Execute(null);
        Assert.Single(graph.Connections);
    }

    [Fact]
    public void Properties_CommitParsedValues_AndRejectBadText()
    {
        using EditorFixture fixture = new();
        GraphViewModel graph = fixture.Graph;
        fixture.Main.AddNode(fixture.Main.Palette.First(x => x.TypeId == WaitCommand.Id), new Point(0, 100));
        NodeViewModel node = graph.Nodes.Single(x => x.Model.Type == WaitCommand.Id);
        graph.Select(node);

        ParameterViewModel duration = Assert.Single(fixture.Main.Properties.Parameters);
        Assert.Equal(WaitCommand.DurationParameter, duration.Name);
        Assert.Equal("1000", duration.Text);

        duration.Text = "2500";
        Assert.Equal(2500, fixture.Session.RequireDocument().Current.Project.Graph.FindNode(node.Id)!.Parameters[WaitCommand.DurationParameter].GetInt64());

        long revision = fixture.Session.RequireDocument().Current.Revision;
        duration.Text = "soon";
        Assert.NotNull(duration.InputError);
        Assert.Equal(revision, fixture.Session.RequireDocument().Current.Revision);

        duration.Text = "";
        Assert.Null(duration.InputError);
        Assert.False(fixture.Session.RequireDocument().Current.Project.Graph.FindNode(node.Id)!.Parameters.ContainsKey(WaitCommand.DurationParameter));

        // A required parameter without default shows the validator's issue on the field.
        fixture.Main.AddNode(fixture.Main.Palette.First(x => x.TypeId == ReturnCommand.Id), new Point(0, 200));
        graph.Select(graph.Nodes.Single(x => x.Model.Type == ReturnCommand.Id));
        Assert.Contains(fixture.Main.Properties.Issues, x => x.Contains(nameof(IssueCode.MissingParameter)));
        Assert.NotNull(Assert.Single(fixture.Main.Properties.Parameters).ValidationError);
        graph.Select(node);

        fixture.Main.Properties.Title = "Short pause";
        Assert.Equal("Short pause", node.Title);
    }

    [Fact]
    public void Save_ThenReopen_KeepsTheGraph()
    {
        using EditorFixture fixture = new();
        fixture.Dialogs.Texts.Enqueue("Gift");
        fixture.Main.AddModuleCommand.Execute(null);
        Assert.True(fixture.Session.RequireDocument().IsDirty);
        Assert.EndsWith("* - AutoGameKit Editor", fixture.Main.WindowTitle);

        fixture.Main.SaveCommand.Execute(null);
        Assert.False(fixture.Session.RequireDocument().IsDirty);
        Assert.True(File.Exists(Path.Combine(fixture.Directory, ProjectFolder.ModulesDirectoryName, "Gift.json")));

        Assert.True(fixture.Main.OpenProjectFolder(fixture.Directory));
        Assert.Equal(2, fixture.Graph.Nodes.Count);
        Assert.Contains("Gift", fixture.Main.Modules);
    }

    [Fact]
    public void ConfirmDiscard_CancelKeepsProjectOpen()
    {
        using EditorFixture fixture = new();
        fixture.Main.AddNode(fixture.Main.Palette.First(x => x.TypeId == WaitCommand.Id), new Point(0, 100));
        fixture.Dialogs.YesNoCancel = null;

        Assert.False(fixture.Main.ConfirmDiscard());

        fixture.Dialogs.YesNoCancel = true;
        Assert.True(fixture.Main.ConfirmDiscard());
        Assert.False(fixture.Session.RequireDocument().IsDirty);
    }

    [Fact]
    public void ModuleRemovedElsewhere_NavigatesBackToProjectGraph()
    {
        using EditorFixture fixture = new();
        fixture.Dialogs.Texts.Enqueue("Boss");
        fixture.Main.AddModuleCommand.Execute(null);
        fixture.Main.Navigate("Boss");

        fixture.Session.RequireDocument().Execute(new Graph.Editing.Edits.RemoveModuleEdit("Boss"), Graph.Editing.Models.EditAuthor.Agent("test"));

        Assert.Null(fixture.Main.CurrentModule);
        Assert.Contains(fixture.Main.Issues, x => x.Issue.Code == IssueCode.ModuleNotFound);
    }
}
