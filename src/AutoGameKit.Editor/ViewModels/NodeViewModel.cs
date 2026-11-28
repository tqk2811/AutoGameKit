using System.Collections.ObjectModel;
using System.Windows;
using AutoGameKit.Graph.Commands.BuiltIn;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>One node of the graph shown; refreshed in place from each new snapshot (<see cref="Update"/>).</summary>
public sealed partial class NodeViewModel : ObservableObject
{
    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _typeName = "";

    [ObservableProperty]
    private Point _location;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _hasErrors;

    [ObservableProperty]
    private bool _hasWarnings;

    [ObservableProperty]
    private string? _issueText;

    [ObservableProperty]
    private bool _isUnknownType;

    public NodeViewModel(string id)
    {
        Id = id;
    }

    public string Id { get; }

    public GraphNode Model { get; private set; } = null!;

    public ICommandDefinition? Definition { get; private set; }

    /// <summary>Module called by a <c>flow.callModule</c> node; double-click opens it.</summary>
    public string? CalledModule => Model?.Type == CallModuleCommand.Id ? CallModuleCommand.GetModuleName(Model) : null;

    public ObservableCollection<ConnectorViewModel> Input { get; } = [];

    public ObservableCollection<ConnectorViewModel> Output { get; } = [];

    /// <summary>Location the model has; differs from <see cref="Location"/> while (or right after) the user drags.</summary>
    public Point ModelLocation => new(Model.Position.X, Model.Position.Y);

    public ConnectorViewModel? FindOutput(string branch) => Output.FirstOrDefault(x => x.Branch == branch);

    internal void Update(GraphNode node, ICommandDefinition? definition, ProjectModel project, IEnumerable<string> connectedBranches,
        IReadOnlyList<GraphIssue> issues)
    {
        Model = node;
        Definition = definition;
        IsUnknownType = definition is null;
        TypeName = definition?.DisplayName ?? node.Type;
        Title = !string.IsNullOrWhiteSpace(node.Title) ? node.Title!
            : CalledModule is { } module ? module
            : TypeName;
        Location = ModelLocation;
        OnPropertyChanged(nameof(CalledModule));

        bool hasInput = definition is null || definition.Role != CommandRole.Entry;
        if (hasInput && Input.Count == 0)
            Input.Add(new ConnectorViewModel(this, null, "in"));
        else if (!hasInput && Input.Count > 0)
            Input.Clear();

        List<BranchDefinition> branches = [.. definition?.GetBranches(node, project) ?? []];
        // Edges on branches the definition does not list (unknown type, removed output) stay visible to be fixed.
        foreach (string branch in connectedBranches)
        {
            if (!branches.Any(x => x.Id == branch))
                branches.Add(new BranchDefinition { Id = branch, DisplayName = branch + " (?)" });
        }
        for (int i = Output.Count - 1; i >= 0; i--)
        {
            if (!branches.Any(x => x.Id == Output[i].Branch))
                Output.RemoveAt(i);
        }
        for (int i = 0; i < branches.Count; i++)
        {
            BranchDefinition branch = branches[i];
            ConnectorViewModel? existing = FindOutput(branch.Id);
            if (existing is null)
            {
                Output.Insert(Math.Min(i, Output.Count), new ConnectorViewModel(this, branch.Id, branch.DisplayName, branch.UnconnectedMeansStuck));
                continue;
            }
            existing.Title = branch.DisplayName;
            existing.UnconnectedMeansStuck = branch.UnconnectedMeansStuck;
            int index = Output.IndexOf(existing);
            if (index != i && i < Output.Count)
                Output.Move(index, i);
        }

        HasErrors = issues.Any(x => x.Severity == IssueSeverity.Error);
        HasWarnings = !HasErrors && issues.Count > 0;
        IssueText = issues.Count == 0 ? null : string.Join(Environment.NewLine, issues.Select(x => $"{x.Severity}: {x.Message}"));
    }

    public override string ToString() => $"{Id} ({Model?.Type})";
}
