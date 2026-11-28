using System.Collections.ObjectModel;
using System.Windows;
using AutoGameKit.Device.Models;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Services.Interfaces;
using AutoGameKit.Editor.Services.Models;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>
/// Main window: project open/new/save, two-level navigation (project graph and module graphs, breadcrumb),
/// command palette, property panel, issues, undo/redo on the shared <see cref="GraphDocument"/>, test runs and log.
/// <para>
/// Document changes may come from any thread (MCP requests): they are posted to the UI thread and applied in
/// revision order; a change older than the one shown is skipped.
/// </para>
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int MaxLogLines = 1000;

    private readonly EditorSession _session;
    private readonly RunController? _runs;
    private readonly IUiDispatcher _ui;
    private readonly IDialogService _dialogs;
    private readonly Func<EditorSettings> _loadSettings;
    private readonly Func<EditorSettings, Task> _applySettings;
    private long _shownRevision = -1;
    private (string? Module, string NodeId)? _runningNode;
    private IDisposable? _closeBlock;

    [ObservableProperty]
    private GraphViewModel? _graph;

    [ObservableProperty]
    private string _windowTitle = "AutoGameKit Editor";

    [ObservableProperty]
    private string _status = "No project open.";

    [ObservableProperty]
    private string _paletteFilter = "";

    [ObservableProperty]
    private DeviceInfo? _selectedDevice;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _mcpStatus = "MCP: off";

    [ObservableProperty]
    private bool _showAllIssues = true;

    /// <param name="runs">Null = no run support (tests).</param>
    /// <param name="loadSettings">Current user settings.</param>
    /// <param name="applySettings">Saves the settings and applies them (MCP server restart).</param>
    public MainViewModel(EditorSession session, RunController? runs, IUiDispatcher ui, IDialogService dialogs,
        Func<EditorSettings> loadSettings, Func<EditorSettings, Task> applySettings)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _runs = runs;
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _loadSettings = loadSettings ?? throw new ArgumentNullException(nameof(loadSettings));
        _applySettings = applySettings ?? throw new ArgumentNullException(nameof(applySettings));
        Properties = new PropertiesViewModel(Execute);

        _session.Changed += (_, e) => _ui.Post(() => OnDocumentChanged(e.Snapshot));
        _session.DocumentReplaced += (_, _) => _ui.Post(OnDocumentReplaced);
        if (_runs is not null)
        {
            _runs.StepStarted += (_, e) => _ui.Post(() => SetRunningNode(e.Module, e.NodeId));
            _runs.Logged += (_, e) => _ui.Post(() => AddLog(e));
            _runs.RunningChanged += (_, _) => _ui.Post(() =>
            {
                IsRunning = _runs.IsRunning;
                if (!IsRunning)
                    SetRunningNode(null, null);
            });
        }
    }

    public PropertiesViewModel Properties { get; }

    public ObservableCollection<BreadcrumbItemViewModel> Breadcrumbs { get; } = [];

    public ObservableCollection<CommandItemViewModel> Palette { get; } = [];

    public ObservableCollection<IssueViewModel> Issues { get; } = [];

    public ObservableCollection<LogEntry> Log { get; } = [];

    public ObservableCollection<DeviceInfo> Devices { get; } = [];

    public ObservableCollection<string> Modules { get; } = [];

    public bool HasProject => _session.Document is not null;

    /// <summary>Module shown; null = project graph.</summary>
    public string? CurrentModule => Graph?.Module;

    public GraphDocument? Document => _session.Document;

    // ---- project ----

    [RelayCommand]
    private void NewProject()
    {
        // Held until the project is replaced: an agent change after the answer would be lost silently.
        using IDisposable block = _session.BlockAgentEdits();
        if (!ConfirmDiscard())
            return;
        string? folder = _dialogs.PickFolder("Choose an empty folder for the new project");
        if (folder is null)
            return;
        string? name = _dialogs.AskText("New project", "Project name:", Path.GetFileName(folder));
        if (string.IsNullOrWhiteSpace(name))
            return;
        Try(() => _session.Create(folder, name.Trim()), "Create project");
    }

    [RelayCommand]
    private void OpenProject()
    {
        using IDisposable block = _session.BlockAgentEdits();
        if (!ConfirmDiscard())
            return;
        string? folder = _dialogs.PickFolder("Open a project folder (containing project.json)");
        if (folder is not null)
            OpenProjectFolder(folder);
    }

    public bool OpenProjectFolder(string folder)
        => Try(() =>
        {
            _session.Open(folder);
            _ = SaveLastProjectAsync(folder);
        }, "Open project");

    [RelayCommand]
    private void Save()
    {
        if (_session.Document is { } document)
            Try(() =>
            {
                document.Save();
                Status = $"Saved to {document.Folder?.RootPath}.";
                RefreshTitle();
            }, "Save");
    }

    /// <summary>
    /// Before the Editor closes: asks to save like <see cref="ConfirmDiscard"/> and, when not cancelled, keeps agent
    /// changes refused for good so none lands after the answer.
    /// </summary>
    public bool ConfirmClose()
    {
        IDisposable block = _session.BlockAgentEdits();
        bool confirmed;
        try
        {
            confirmed = ConfirmDiscard();
        }
        catch
        {
            block.Dispose();
            throw;
        }
        // Cancelled, or a block is already kept by an earlier answer: this one is not needed.
        if (!confirmed || _closeBlock is not null)
        {
            block.Dispose();
            return confirmed;
        }
        _closeBlock = block;
        return true;
    }

    /// <summary>
    /// False when the user cancelled; true when there was nothing to save or it was saved/discarded. Agent changes
    /// are refused while the user is asked; callers about to replace the project hold the block until then.
    /// </summary>
    public bool ConfirmDiscard()
    {
        using IDisposable block = _session.BlockAgentEdits();
        if (_session.Document is not { IsDirty: true } document)
            return true;
        bool? answer = _dialogs.AskYesNoCancel("Unsaved changes", $"Save the changes of '{document.Current.Project.Name}'?");
        if (answer is null)
            return false;
        if (answer == true)
            return Try(document.Save, "Save");
        return true;
    }

    [RelayCommand]
    private void Undo()
    {
        if (_session.Document is { } document)
            Report(document.Undo(_session.User));
    }

    [RelayCommand]
    private void Redo()
    {
        if (_session.Document is { } document)
            Report(document.Redo(_session.User));
    }

    [RelayCommand]
    private void Delete() => Graph?.DeleteSelection();

    [RelayCommand]
    private async Task OpenSettings()
    {
        SettingsViewModel settings = new(_loadSettings());
        if (!_dialogs.ShowSettings(settings))
            return;
        if (settings.TryBuild() is { } built)
        {
            try
            {
                await _applySettings(built);
                Status = "Settings saved.";
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("Settings", ex.Message);
            }
        }
    }

    // ---- navigation ----

    /// <summary>Shows the project graph (null) or a module graph.</summary>
    public void Navigate(string? module)
    {
        if (_session.Document is not { } document)
            return;
        ProjectSnapshot snapshot = document.Current;
        if (module is not null && !snapshot.Project.Modules.TryGetValue(module, out ModuleModel? found))
        {
            Status = $"Module '{module}' does not exist.";
            return;
        }
        string? actual = module is null ? null : snapshot.Project.Modules[module].Name;
        if (Graph is not null)
            Graph.ModuleOpenRequested -= OnModuleOpenRequested;
        GraphViewModel graph = new(actual, _session.Registry, Execute);
        graph.ModuleOpenRequested += OnModuleOpenRequested;
        graph.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GraphViewModel.SelectedNode))
                ShowProperties();
        };
        graph.Sync(snapshot.Project, snapshot.Report);
        Graph = graph;
        OnPropertyChanged(nameof(CurrentModule));
        RefreshBreadcrumbs(snapshot.Project);
        RefreshPalette();
        RefreshIssues(snapshot.Report);
        ApplyRunningNode();
        ShowProperties();
    }

    [RelayCommand]
    private void NavigateTo(BreadcrumbItemViewModel? item) => Navigate(item?.Module);

    [RelayCommand]
    private void GoToIssue(IssueViewModel? issue)
    {
        if (issue is null)
            return;
        if (!string.Equals(issue.Issue.Module, CurrentModule, StringComparison.OrdinalIgnoreCase))
            Navigate(issue.Issue.Module);
        if (issue.Issue.NodeId is { } id && Graph?.FindNode(id) is { } node)
            Graph.Select(node);
    }

    private void OnModuleOpenRequested(object? sender, string module) => Navigate(module);

    // ---- palette ----

    partial void OnPaletteFilterChanged(string value) => RefreshPalette();

    partial void OnSelectedDeviceChanged(DeviceInfo? value)
    {
        if (_runs is not null)
            _runs.SelectedDeviceKey = value?.Key;
    }

    /// <summary>Adds a node of <paramref name="item"/> at <paramref name="location"/> (palette drop or double-click).</summary>
    public void AddNode(CommandItemViewModel? item, Point location)
    {
        if (item is null || Graph is null)
            return;
        Report(Graph.AddNode(item.Definition, location));
    }

    [RelayCommand]
    private void AddModule()
    {
        if (_session.Document is null)
            return;
        string? name = _dialogs.AskText("New module", "Module name:");
        if (string.IsNullOrWhiteSpace(name))
            return;
        name = name.Trim();
        ModuleModel module = ModuleModel.Create(name) with
        {
            Graph = new GraphModel { Nodes = [new GraphNode { Id = "start", Type = EntryCommand.Id }] },
        };
        GraphNode call = new() { Id = "", Type = CallModuleCommand.Id, Position = NextFreePosition(null) };
        call = call with { Parameters = call.Parameters.Add(CallModuleCommand.ModuleParameter, JsonValues.From(name)) };
        Report(Execute(new CompositeEdit($"Add module '{name}'", [new AddModuleEdit(module), new AddNodeEdit(null, call)])));
    }

    [RelayCommand]
    private void RenameModule()
    {
        if (CurrentModule is not { } module)
            return;
        string? name = _dialogs.AskText("Rename module", "New name:", module);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == module)
            return;
        if (Execute(new RenameModuleEdit(module, name.Trim())) is { Applied: true })
            Navigate(name.Trim());
    }

    [RelayCommand]
    private void EditModuleOutputs()
    {
        if (CurrentModule is not { } module || _session.Document?.Current.Project.Modules.GetValueOrDefault(module) is not { } model)
            return;
        string? text = _dialogs.AskText("Module outputs", "Result branches, comma separated:", string.Join(", ", model.Outputs));
        if (text is null)
            return;
        string[] outputs = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Report(Execute(new UpdateModuleEdit(module, model.Description, outputs)));
    }

    // ---- run ----

    [RelayCommand]
    private async Task RefreshDevices()
    {
        if (_runs is null)
            return;
        try
        {
            IReadOnlyList<DeviceInfo> devices = await _runs.ListDevicesAsync();
            string? selected = SelectedDevice?.Key;
            Devices.Clear();
            foreach (DeviceInfo device in devices)
                Devices.Add(device);
            SelectedDevice = Devices.FirstOrDefault(x => x.Key == selected) ?? Devices.FirstOrDefault();
            Status = $"{Devices.Count} device(s).";
        }
        catch (Exception ex)
        {
            Status = $"Listing devices failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private Task Run() => StartRunAsync(null);

    [RelayCommand]
    private Task RunModule() => CurrentModule is { } module ? StartRunAsync(module) : Task.CompletedTask;

    [RelayCommand]
    private void Stop() => _runs?.Stop();

    [RelayCommand]
    private void ClearLog() => Log.Clear();

    private async Task StartRunAsync(string? module)
    {
        if (_runs is null || _session.Document is null)
            return;
        if (SelectedDevice is not { } device)
        {
            Status = "Choose a device first (Refresh devices).";
            return;
        }
        try
        {
            await _runs.StartAsync(device, module);
            IsRunning = _runs.IsRunning;
        }
        catch (Exception ex)
        {
            Status = $"Run failed to start: {ex.Message}";
        }
    }

    /// <summary>Highlights the node being run (null = none); kept when navigating.</summary>
    public void SetRunningNode(string? module, string? nodeId)
    {
        _runningNode = nodeId is null ? null : (module, nodeId);
        ApplyRunningNode();
    }

    public void SetMcpStatus(string text) => McpStatus = text;

    internal void AddLog(LogEntry entry)
    {
        Log.Add(entry);
        while (Log.Count > MaxLogLines)
            Log.RemoveAt(0);
    }

    // ---- document events ----

    /// <summary>Applies an edit as the Editor user and reports failures in the status bar.</summary>
    internal EditResult? Execute(IGraphEdit edit)
    {
        if (_session.Document is null)
            return null;
        EditResult result = _session.Execute(edit);
        Report(result);
        // The UI thread made the change: show it now rather than waiting for the posted event.
        if (_ui.CheckAccess())
            OnDocumentChanged(result.Snapshot);
        return result;
    }

    private void OnDocumentReplaced()
    {
        _shownRevision = -1;
        // A run of the previous project is being stopped (RunController); never highlight its nodes here.
        _runningNode = null;
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(Document));
        if (_session.Document is { } document)
        {
            Navigate(null);
            _shownRevision = document.Current.Revision;
            Status = $"Opened {document.Folder?.RootPath}.";
            RefreshModules(document.Current.Project);
        }
        else
        {
            Graph = null;
            Breadcrumbs.Clear();
            Palette.Clear();
            Issues.Clear();
            Properties.Show(null, null, new ProjectModel { Name = "" }, ValidationReport.Empty);
            Status = "No project open.";
        }
        RefreshTitle();
    }

    private void OnDocumentChanged(ProjectSnapshot snapshot)
    {
        if (_session.Document is not { } document || snapshot.Revision <= _shownRevision)
            return;
        // Always show the newest state, even when an older event arrives first.
        snapshot = document.Current;
        _shownRevision = snapshot.Revision;
        if (CurrentModule is { } module && !snapshot.Project.Modules.ContainsKey(module))
        {
            Navigate(null);
            Status = $"Module '{module}' was removed.";
        }
        else
        {
            Graph?.Sync(snapshot.Project, snapshot.Report);
            RefreshBreadcrumbs(snapshot.Project);
            RefreshIssues(snapshot.Report);
            ApplyRunningNode();
            ShowProperties();
        }
        RefreshModules(snapshot.Project);
        RefreshTitle();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private void Report(EditResult? result)
    {
        if (result is null)
            return;
        if (!result.Applied)
            Status = result.Error ?? "The change was not applied.";
        else if (result.Record is { } record)
            Status = result.IntroducedIssues.Count == 0 ? record.Description : $"{record.Description} ({result.IntroducedIssues.Count} new issue(s))";
        if (result.Warnings.Count > 0)
            Status += " Warning: " + string.Join(" ", result.Warnings);
    }

    private void ShowProperties()
    {
        if (_session.Document is not { } document)
            return;
        ProjectSnapshot snapshot = document.Current;
        Properties.Show(CurrentModule, Graph?.SelectedNode, snapshot.Project, snapshot.Report);
    }

    private void ApplyRunningNode()
    {
        if (Graph is null)
            return;
        bool here = _runningNode is { } running && string.Equals(running.Module, Graph.Module, StringComparison.OrdinalIgnoreCase);
        Graph.SetRunning(here ? _runningNode!.Value.NodeId : null);
    }

    private void RefreshTitle()
    {
        GraphDocument? document = _session.Document;
        WindowTitle = document is null
            ? "AutoGameKit Editor"
            : $"{document.Current.Project.Name}{(document.IsDirty ? " *" : "")} - AutoGameKit Editor";
    }

    private void RefreshBreadcrumbs(ProjectModel project)
    {
        Breadcrumbs.Clear();
        Breadcrumbs.Add(new BreadcrumbItemViewModel(project.Name, null));
        if (CurrentModule is { } module)
            Breadcrumbs.Add(new BreadcrumbItemViewModel(module, module));
    }

    private void RefreshModules(ProjectModel project)
    {
        if (Modules.SequenceEqual(project.Modules.Keys))
            return;
        Modules.Clear();
        foreach (string name in project.Modules.Keys)
            Modules.Add(name);
    }

    private void RefreshPalette()
    {
        Palette.Clear();
        if (_session.Document is null)
            return;
        GraphLevel level = CurrentModule is null ? GraphLevel.Project : GraphLevel.Module;
        string filter = PaletteFilter.Trim();
        foreach (ICommandDefinition definition in _session.Registry.Definitions
            .Where(x => x.Levels.HasFlag(level))
            .Where(x => filter.Length == 0
                || x.DisplayName.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || x.TypeId.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Group, StringComparer.Ordinal)
            .ThenBy(x => x.DisplayName, StringComparer.CurrentCulture))
        {
            Palette.Add(new CommandItemViewModel(definition));
        }
    }

    partial void OnShowAllIssuesChanged(bool value)
    {
        if (_session.Document is { } document)
            RefreshIssues(document.Current.Report);
    }

    private void RefreshIssues(ValidationReport report)
    {
        Issues.Clear();
        IEnumerable<GraphIssue> issues = ShowAllIssues ? report.Issues : report.For(CurrentModule);
        foreach (GraphIssue issue in issues.OrderByDescending(x => x.IsBlocking).ThenByDescending(x => x.Severity))
            Issues.Add(new IssueViewModel(issue));
    }

    private NodePosition NextFreePosition(string? module)
    {
        GraphModel graph = _session.Document?.Current.Project.GetGraph(module) ?? GraphModel.Empty;
        double y = graph.Nodes.Length == 0 ? 0 : graph.Nodes.Max(x => x.Position.Y) + 120;
        return new NodePosition(0, y);
    }

    private async Task SaveLastProjectAsync(string folder)
    {
        try
        {
            await _applySettings(_loadSettings() with { LastProjectDirectory = Path.GetFullPath(folder) });
        }
        catch (Exception)
        {
            // Remembering the last project is a convenience; never fail the open for it.
        }
    }

    private bool Try(Action action, string what)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(what, ex.Message);
            Status = $"{what} failed: {ex.Message}";
            return false;
        }
    }
}
