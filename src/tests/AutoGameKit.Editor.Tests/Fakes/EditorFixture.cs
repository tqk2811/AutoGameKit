using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Runtime;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>A new project in a temp folder, a session and a main view model on an inline dispatcher. Deletes the folder on dispose.</summary>
internal sealed class EditorFixture : IDisposable
{
    public EditorFixture()
    {
        Directory = Path.Combine(Path.GetTempPath(), "AutoGameKit.Editor.Tests", Guid.NewGuid().ToString("N"));
        Session = new EditorSession(CommandCatalog.CreateDefault(), EditAuthor.Human("tester"));
        Main = new MainViewModel(Session, null, new InlineDispatcher(), Dialogs, () => Settings, x =>
        {
            Settings = x;
            return Task.CompletedTask;
        });
        Session.Create(Directory, "Test project");
    }

    public string Directory { get; }

    public EditorSession Session { get; }

    public FakeDialogs Dialogs { get; } = new();

    public EditorSettings Settings { get; private set; } = new();

    public MainViewModel Main { get; }

    public GraphViewModel Graph => Main.Graph ?? throw new InvalidOperationException("No graph shown.");

    public void Dispose()
    {
        Session.Dispose();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
