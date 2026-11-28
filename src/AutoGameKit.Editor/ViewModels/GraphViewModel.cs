using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>
/// The graph of one scope (the project graph when <see cref="Module"/> is null, else a module graph) as Nodify items.
/// Never changes the model itself: every user action becomes an <see cref="IGraphEdit"/> handed to the execute
/// callback, and the view follows the next snapshot through <see cref="Sync"/>.
/// </summary>
public sealed partial class GraphViewModel : ObservableObject
{
    private readonly CommandRegistry _registry;
    private readonly Func<IGraphEdit, EditResult?> _execute;
    private readonly Dictionary<string, NodeViewModel> _byId = new(StringComparer.Ordinal);

    [ObservableProperty]
    private NodeViewModel? _selectedNode;

    /// <param name="execute">Applies an edit to the document; returns null when no project is open.</param>
    public GraphViewModel(string? module, CommandRegistry registry, Func<IGraphEdit, EditResult?> execute)
    {
        Module = module;
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
    }

    /// <summary>Module shown; null = project graph.</summary>
    public string? Module { get; }

    public ObservableCollection<NodeViewModel> Nodes { get; } = [];

    public ObservableCollection<ConnectionViewModel> Connections { get; } = [];

    public PendingConnectionViewModel PendingConnection { get; } = new();

    /// <summary>A module call node was double-clicked: the main view model opens that module.</summary>
    public event EventHandler<string>? ModuleOpenRequested;

    public NodeViewModel? FindNode(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Refreshes nodes and connections from <paramref name="project"/>, keeping view models of nodes still there.</summary>
    public void Sync(ProjectModel project, ValidationReport report)
    {
        GraphModel graph;
        try
        {
            graph = project.GetGraph(Module);
        }
        catch (KeyNotFoundException)
        {
            graph = GraphModel.Empty;
        }

        HashSet<string> ids = new(graph.Nodes.Select(x => x.Id), StringComparer.Ordinal);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            if (!ids.Contains(Nodes[i].Id))
            {
                _byId.Remove(Nodes[i].Id);
                Nodes.RemoveAt(i);
            }
        }

        ILookup<string, GraphIssue> issues = report.For(Module).Where(x => x.NodeId is not null).ToLookup(x => x.NodeId!, StringComparer.Ordinal);
        ILookup<string, string> edgeBranches = graph.Edges.ToLookup(x => x.From, x => x.Branch, StringComparer.Ordinal);
        foreach (GraphNode node in graph.Nodes)
        {
            if (!_byId.TryGetValue(node.Id, out NodeViewModel? item))
            {
                item = new NodeViewModel(node.Id);
                _byId.Add(node.Id, item);
                Nodes.Add(item);
            }
            _registry.TryGet(node.Type, out ICommandDefinition definition);
            item.Update(node, definition, project, edgeBranches[node.Id], issues[node.Id].ToList());
        }

        Connections.Clear();
        foreach (NodeViewModel node in Nodes)
        {
            foreach (ConnectorViewModel output in node.Output)
                output.IsConnected = false;
            foreach (ConnectorViewModel input in node.Input)
                input.IsConnected = false;
        }
        foreach (GraphEdge edge in graph.Edges)
        {
            if (FindNode(edge.From)?.FindOutput(edge.Branch) is not { } source || FindNode(edge.To) is not { } target
                || target.Input.FirstOrDefault() is not { } input)
            {
                continue;
            }
            source.IsConnected = true;
            input.IsConnected = true;
            Connections.Add(new ConnectionViewModel(source, input));
        }

        if (SelectedNode is not null && !_byId.ContainsKey(SelectedNode.Id))
            SelectedNode = null;
    }

    /// <summary>Highlights <paramref name="nodeId"/> (null = none) as the step being run.</summary>
    public void SetRunning(string? nodeId)
    {
        foreach (NodeViewModel node in Nodes)
            node.IsRunning = node.Id == nodeId;
    }

    /// <summary>Adds a node of <paramref name="definition"/> at <paramref name="location"/> with its default parameters.</summary>
    public EditResult? AddNode(ICommandDefinition definition, Point location)
    {
        ArgumentNullException.ThrowIfNull(definition);
        GraphNode node = new() { Id = "", Type = definition.TypeId, Position = new NodePosition(location.X, location.Y) };
        foreach (ParameterDefinition parameter in definition.Parameters)
        {
            if (parameter.Default is JsonElement value)
                node = node with { Parameters = node.Parameters.SetItem(parameter.Name, value) };
        }
        EditResult? result = _execute(new AddNodeEdit(Module, node));
        if (result is { Applied: true, AddedNodes: [var added, ..] } && FindNode(added.NodeId) is { } created)
            Select(created);
        return result;
    }

    public void Select(NodeViewModel? node)
    {
        foreach (NodeViewModel item in Nodes)
            item.IsSelected = ReferenceEquals(item, node);
        SelectedNode = node;
    }

    /// <summary>Called by the view when a node container is (un)selected.</summary>
    public void OnSelectionChanged()
    {
        List<NodeViewModel> selected = Nodes.Where(x => x.IsSelected).ToList();
        SelectedNode = selected.Count == 1 ? selected[0] : null;
    }

    /// <summary>Parameter: Nodify's <c>Tuple&lt;object, object&gt;</c> (source, target) of the editor's ConnectionCompletedCommand.</summary>
    [RelayCommand]
    private void Connect(object? parameter)
    {
        if (parameter is not Tuple<object, object> pair)
            return;
        Connect(pair.Item1 as ConnectorViewModel, pair.Item2 as ConnectorViewModel);
    }

    /// <summary>Connects an output to an input; given in any order.</summary>
    public EditResult? Connect(ConnectorViewModel? a, ConnectorViewModel? b)
    {
        if (a is null || b is null || a.IsInput == b.IsInput)
            return null;
        ConnectorViewModel output = a.IsInput ? b : a;
        ConnectorViewModel input = a.IsInput ? a : b;
        return _execute(new ConnectEdit(Module, output.Node.Id, output.Branch!, input.Node.Id));
    }

    /// <summary>Alt+click on a connector: removes its edges.</summary>
    [RelayCommand]
    private void DisconnectConnector(ConnectorViewModel? connector)
    {
        if (connector is null)
            return;
        List<IGraphEdit> edits = Connections
            .Where(x => ReferenceEquals(x.Source, connector) || ReferenceEquals(x.Target, connector))
            .Select(x => (IGraphEdit)new DisconnectEdit(Module, x.Source.Node.Id, x.Branch))
            .ToList();
        ExecuteAll(edits, $"Disconnect {connector}");
    }

    [RelayCommand]
    private void RemoveConnection(ConnectionViewModel? connection)
    {
        if (connection is not null)
            _execute(new DisconnectEdit(Module, connection.Source.Node.Id, connection.Branch));
    }

    /// <summary>End of a drag: one undo step moving every node whose location changed.</summary>
    [RelayCommand]
    public void CommitMoves()
    {
        List<IGraphEdit> edits = Nodes
            .Where(x => x.Location != x.ModelLocation)
            .Select(x => (IGraphEdit)new MoveNodeEdit(Module, x.Id, new NodePosition(Math.Round(x.Location.X), Math.Round(x.Location.Y))))
            .ToList();
        ExecuteAll(edits, edits.Count == 1 ? edits[0].Description : $"Move {edits.Count} nodes");
    }

    [RelayCommand]
    public void DeleteSelection()
    {
        List<IGraphEdit> edits = Nodes.Where(x => x.IsSelected).Select(x => (IGraphEdit)new RemoveNodeEdit(Module, x.Id)).ToList();
        ExecuteAll(edits, $"Remove {edits.Count} nodes");
    }

    [RelayCommand]
    private void OpenNode(NodeViewModel? node)
    {
        if (node?.CalledModule is { } module)
            ModuleOpenRequested?.Invoke(this, module);
    }

    private void ExecuteAll(List<IGraphEdit> edits, string description)
    {
        if (edits.Count == 1)
            _execute(edits[0]);
        else if (edits.Count > 1)
            _execute(new CompositeEdit(description, edits));
    }
}
