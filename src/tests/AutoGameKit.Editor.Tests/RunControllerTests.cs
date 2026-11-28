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
    public async Task Stop_WhileOpeningTheDevice_CancelsTheStartAndEndsTheWait()
    {
        using EditorFixture fixture = new();
        BlockingDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        try
        {
            Task start = runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
            await provider.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Task wait = runs.WaitAsync();
            Assert.True(runs.IsRunning);

            runs.Stop();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.False(runs.IsRunning);
        }
        finally
        {
            provider.Release();
        }
    }

    [Fact]
    public async Task Dispose_WhileOpeningTheDevice_CancelsTheStart()
    {
        using EditorFixture fixture = new();
        BlockingDeviceProvider provider = new();
        RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        try
        {
            Task start = runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
            await provider.OpenStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Task dispose = runs.DisposeAsync().AsTask();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            // The device manager still waits for the provider's open before releasing it.
            provider.Release();
            await dispose.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            provider.Release();
        }
    }

    [Fact]
    public async Task ClosingTheProject_StopsTheRunAndDropsItsSteps()
    {
        using EditorFixture fixture = new();
        GraphViewModel graph = fixture.Graph;
        fixture.Main.AddNode(fixture.Main.Palette.First(x => x.TypeId == WaitCommand.Id), new Point(200, 0));
        NodeViewModel wait = graph.Nodes.Single(x => x.Model.Type == WaitCommand.Id);
        fixture.Session.Execute(new SetParameterEdit(null, wait.Id, WaitCommand.DurationParameter, Graph.Helpers.JsonValues.From(60_000)));
        graph.Connect(graph.FindNode("start")!.Output[0], wait.Input[0]);
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [new FakeDeviceProvider()]);
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int afterClose = 0;
        bool closed = false;
        runs.StepStarted += (_, e) =>
        {
            if (Volatile.Read(ref closed))
                Interlocked.Increment(ref afterClose);
            if (e.NodeId == wait.Id)
                waiting.TrySetResult();
        };
        await runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Volatile.Write(ref closed, true);
        fixture.Session.Close();

        await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(runs.IsRunning);
        Assert.Equal(0, Volatile.Read(ref afterClose));
        Assert.Contains(runs.Log, x => x.Message.Contains("closed or replaced"));
    }

    [Fact]
    public async Task Start_WhenTheProjectIsReplacedMeanwhile_IsRefusedAndRunsNothing()
    {
        using EditorFixture fixture = new();
        FakeDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        string other = Path.Combine(Path.GetTempPath(), "AutoGameKit.Editor.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            // The project is swapped between reading the document and taking the lock.
            runs.BeforeStartLock = () => fixture.Session.Create(other, "Other");

            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Contains("changed", ex.Message);
            Assert.False(runs.IsRunning);
            Assert.Null(provider.Opened);
            // Not stuck: the next start (on the new project) works.
            runs.BeforeStartLock = null;
            await runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken);
            await runs.WaitAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        finally
        {
            fixture.Session.Close();
            try
            {
                Directory.Delete(other, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Start_AfterDispose_ThrowsObjectDisposed()
    {
        using EditorFixture fixture = new();
        FakeDeviceProvider provider = new();
        RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        await runs.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => runs.StartAsync(FakeDeviceProvider.Device, cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(runs.IsRunning);
        Assert.Empty(runs.Log);
        Assert.Null(provider.Opened);
    }

    [Fact]
    public async Task Start_DenyReasonIsCheckedUnderTheStartLock()
    {
        using EditorFixture fixture = new();
        FakeDeviceProvider provider = new();
        await using RunController runs = new(fixture.Session, () => new EditorSettings(), [provider]);
        bool allowed = true;
        // Allowed when first asked by the caller, no longer by the time the start decides.
        runs.BeforeStartLock = () => allowed = false;

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => runs.StartAsync(FakeDeviceProvider.Device, null, TestContext.Current.CancellationToken, () => allowed ? null : "not allowed any more"));

        Assert.Equal("not allowed any more", ex.Message);
        Assert.False(runs.IsRunning);
        Assert.Null(provider.Opened);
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
