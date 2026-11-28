using System.Windows;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.Tests.Fakes;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation;
using AutoGameKit.Runtime;
using AutoGameKit.Runtime.Commands.Actions;
using AutoGameKit.Runtime.Commands.Control;
using AutoGameKit.Runtime.Models;

namespace AutoGameKit.Editor.Tests;

public sealed class RunControllerTests
{
    [Fact]
    public async Task Run_OnFakeDevice_ReportsStepsAndEnds()
    {
        using EditorFixture fixture = new();
        GraphViewModel graph = fixture.Graph;
        fixture.Main.AddNode(fixture.Main.Palette.First(x => x.TypeId == WaitCommand.Id), new Point(200, 0));
        NodeViewModel wait = graph.Nodes.Single(x => x.Model.Type == WaitCommand.Id);
        fixture.Session.Execute(new SetParameterEdit(null, wait.Id, WaitCommand.DurationParameter, Graph.Helpers.JsonValues.From(10)));
        graph.Connect(graph.FindNode("start")!.Output[0], wait.Input[0]);

        FakeDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        List<StepEventArgs> started = [];
        runs.StepStarted += (_, e) =>
        {
            lock (started)
                started.Add(e);
        };

        await runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.False(runs.IsRunning);
        lock (started)
            Assert.Contains(started, x => x.NodeId == wait.Id);
        Assert.Contains(runs.Log, x => x.Message.Contains("Completed"));
    }

    [Fact]
    public async Task Run_WithBlockingIssues_IsRejectedInTheLog()
    {
        using EditorFixture fixture = new();
        // A node of an unknown type is a blocking issue.
        fixture.Session.Execute(new AddNodeEdit(null, new GraphNode { Id = "bad", Type = "plugin.missing" }));

        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [new FakeDeviceProvider()]);
        await runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Contains(runs.Log, x => x.Message.Contains("rejected"));
    }

    [Fact]
    public void ModuleAsEntry_IsAValidProjectGraph()
    {
        ProjectModel project = EditorSession.CreateProject("p").WithModule(ModuleModel.Create("Login") with
        {
            Graph = new GraphModel
            {
                Nodes =
                [
                    new GraphNode { Id = "start", Type = EntryCommand.Id },
                    new GraphNode { Id = "back", Type = BackCommand.Id },
                ],
                Edges = [new GraphEdge { From = "start", Branch = "next", To = "back" }],
            },
        });

        ProjectModel runnable = RunController.WithModuleAsEntry(project, "Login");

        GraphValidator validator = new(CommandCatalog.CreateDefault().Commands);
        Assert.False(validator.Validate(runnable).HasBlocking);
        Assert.Equal(2, runnable.Graph.Nodes.Length);
    }
}
