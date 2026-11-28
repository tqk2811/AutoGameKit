using System.Collections.ObjectModel;
using System.Text.Json;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>
/// Property panel of the selected node: title and the parameters its command declares, with the validation
/// issues of that node. Rebuilt when the selection changes, refreshed in place on every snapshot.
/// </summary>
public sealed partial class PropertiesViewModel : ObservableObject
{
    private readonly Func<IGraphEdit, EditResult?> _execute;
    private bool _refreshing;

    [ObservableProperty]
    private NodeViewModel? _node;

    [ObservableProperty]
    private string _title = "";

    public PropertiesViewModel(Func<IGraphEdit, EditResult?> execute)
    {
        _execute = execute;
    }

    public string? Module { get; private set; }

    public ObservableCollection<ParameterViewModel> Parameters { get; } = [];

    public ObservableCollection<string> Issues { get; } = [];

    /// <summary>Unknown parameters stored on the node (not declared by its command), as <c>name = json</c>.</summary>
    public ObservableCollection<string> ExtraParameters { get; } = [];

    public bool HasNode => Node is not null;

    public string Header => Node is null ? "" : $"{Node.Id} — {Node.TypeName}";

    public string? Description => Node?.Definition?.Description;

    /// <summary>Shows <paramref name="node"/> of <paramref name="module"/>; null clears the panel.</summary>
    public void Show(string? module, NodeViewModel? node, ProjectModel project, ValidationReport report)
    {
        bool sameDefinition = node is not null && ReferenceEquals(node, Node) && Module == module
            && Parameters.Select(x => x.Definition).SequenceEqual(node.Definition?.Parameters ?? []);
        Module = module;
        Node = node;
        if (!sameDefinition)
        {
            Parameters.Clear();
            if (node?.Definition is { } definition)
            {
                foreach (ParameterDefinition parameter in definition.Parameters)
                    Parameters.Add(new ParameterViewModel(parameter, ChoicesOf(parameter, project), CommitParameter));
            }
        }
        Refresh(project, report);
        OnPropertyChanged(nameof(HasNode));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(Description));
    }

    private void Refresh(ProjectModel project, ValidationReport report)
    {
        Issues.Clear();
        ExtraParameters.Clear();
        if (Node is null)
            return;
        GraphNode model = Node.Model;
        _refreshing = true;
        try
        {
            Title = model.Title ?? "";
        }
        finally
        {
            _refreshing = false;
        }
        List<GraphIssue> issues = report.For(Module).Where(x => x.NodeId == Node.Id).ToList();
        foreach (ParameterViewModel parameter in Parameters)
        {
            JsonElement? value = model.Parameters.TryGetValue(parameter.Name, out JsonElement found) ? found : null;
            string? error = issues.FirstOrDefault(x => x.Parameter == parameter.Name)?.Message;
            parameter.Refresh(value, error);
        }
        foreach (GraphIssue issue in issues)
            Issues.Add($"{issue.Severity} {issue.Code}: {issue.Message}");
        HashSet<string> declared = new(Parameters.Select(x => x.Name), StringComparer.Ordinal);
        foreach (KeyValuePair<string, JsonElement> pair in model.Parameters.Where(x => !declared.Contains(x.Key)))
            ExtraParameters.Add($"{pair.Key} = {pair.Value.GetRawText()}");
    }

    partial void OnTitleChanged(string value)
    {
        if (_refreshing || Node is null)
            return;
        string? title = string.IsNullOrWhiteSpace(value) ? null : value;
        if (title != Node.Model.Title)
            _execute(new SetNodeTitleEdit(Module, Node.Id, title));
    }

    private void CommitParameter(string name, JsonElement? value)
    {
        if (Node is null)
            return;
        JsonElement? current = Node.Model.Parameters.TryGetValue(name, out JsonElement found) ? found : null;
        if (current?.GetRawText() == value?.GetRawText())
            return;
        _execute(new SetParameterEdit(Module, Node.Id, name, value));
    }

    private static IReadOnlyList<string> ChoicesOf(ParameterDefinition parameter, ProjectModel project) => parameter.Kind switch
    {
        ParameterKind.Enum => parameter.EnumValues ?? [],
        ParameterKind.Module => project.Modules.Keys.ToList(),
        _ => [],
    };
}
