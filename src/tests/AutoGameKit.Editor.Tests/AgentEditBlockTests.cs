using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Tests.Fakes;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Models;
using ModelContextProtocol;

namespace AutoGameKit.Editor.Tests;

/// <summary>Agent (MCP) changes are refused while the user decides about unsaved changes, so none is lost.</summary>
public sealed class AgentEditBlockTests
{
    [Fact]
    public void OpenProject_AgentChangeWhileAsking_IsRefused()
    {
        using EditorFixture fixture = new();
        MakeDirty(fixture);
        GraphTools tools = new(fixture.Session);
        Exception? whileAsking = null;
        fixture.Dialogs.YesNoCancel = false;
        fixture.Dialogs.WhileAsking = () => whileAsking = Record.Exception(() => tools.SaveProject());

        fixture.Main.OpenProjectCommand.Execute(null);

        McpException busy = Assert.IsType<McpException>(whileAsking);
        Assert.Contains("busy", busy.Message);
        // Released once the command ended (the folder dialog was cancelled).
        Assert.False(fixture.Session.AgentEditsBlocked);
        tools.SaveProject();
    }

    [Fact]
    public void ConfirmClose_KeepsAgentChangesRefused()
    {
        using EditorFixture fixture = new();
        MakeDirty(fixture);
        fixture.Dialogs.YesNoCancel = false;

        Assert.True(fixture.Main.ConfirmClose());

        Assert.Throws<EditorBusyException>(() => fixture.Session.RunAgentEdit(Move));
        Assert.True(fixture.Session.RequireDocument().IsDirty);
    }

    [Fact]
    public void ConfirmClose_Cancelled_AllowsAgentChangesAgain()
    {
        using EditorFixture fixture = new();
        MakeDirty(fixture);
        fixture.Dialogs.YesNoCancel = null;

        Assert.False(fixture.Main.ConfirmClose());

        Assert.True(fixture.Session.RunAgentEdit(Move).Applied);
    }

    [Fact]
    public void ConfirmClose_WhenTheQuestionThrows_ReleasesTheBlock()
    {
        using EditorFixture fixture = new();
        MakeDirty(fixture);
        fixture.Dialogs.WhileAsking = () => throw new InvalidOperationException("dialog failed");

        Assert.Throws<InvalidOperationException>(() => fixture.Main.ConfirmClose());

        Assert.False(fixture.Session.AgentEditsBlocked);
        Assert.Equal(0, fixture.Session.AgentEditBlocks);
    }

    [Fact]
    public void ConfirmClose_Twice_KeepsOnlyOneBlock()
    {
        using EditorFixture fixture = new();
        MakeDirty(fixture);
        fixture.Dialogs.YesNoCancel = false;

        Assert.True(fixture.Main.ConfirmClose());
        Assert.True(fixture.Main.ConfirmClose());

        Assert.Equal(1, fixture.Session.AgentEditBlocks);
    }

    private static Graph.Editing.Models.EditResult Move(Graph.Editing.GraphDocument document)
        => document.Execute(new MoveNodeEdit(null, "start", new NodePosition(9, 9)), Graph.Editing.Models.EditAuthor.Agent("test"));

    private static void MakeDirty(EditorFixture fixture)
        => fixture.Session.Execute(new MoveNodeEdit(null, "start", new NodePosition(5, 5)));
}
