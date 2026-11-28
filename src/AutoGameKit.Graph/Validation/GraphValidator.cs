using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Helpers;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Validation;

/// <summary>
/// Checks a whole project: the project graph and every module graph. The Editor, MCP and
/// <c>GraphDocument</c> all use this one validator, so every change is checked the same way.
/// Stateless apart from its collaborators: safe to call from many threads on different models.
/// </summary>
public sealed class GraphValidator
{
    private readonly CommandRegistry _registry;
    private readonly Func<string, bool>? _assetExists;

    /// <param name="registry">Command definitions used to check nodes.</param>
    /// <param name="assetExists">
    /// Tells whether a template path exists (for example <see cref="ProjectFolder.AssetExists"/>);
    /// null skips the existence check (model not saved yet, tests).
    /// </param>
    public GraphValidator(CommandRegistry registry, Func<string, bool>? assetExists = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _assetExists = assetExists;
    }

    public CommandRegistry Registry => _registry;

    /// <param name="project">The project to check.</param>
    /// <param name="previous">Report of an earlier state of the same project, reused where possible.</param>
    public ValidationReport Validate(ProjectModel project, ValidationReport? previous = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        List<GraphIssue> issues = [];

        CheckVariables(issues, null, project.Variables);
        new Pass(this, project, null, issues).Run();

        foreach (ModuleModel module in project.Modules.Values)
        {
            if (!ModuleNames.IsValid(module.Name))
                issues.Add(GraphIssue.Create(IssueCode.InvalidModuleName, $"'{module.Name}' cannot be used as a file name.", module.Name));
            CheckOutputs(issues, module);
            CheckVariables(issues, module.Name, module.Variables);
            new Pass(this, project, module, issues).Run();
        }
        return new ValidationReport(issues);
    }

    private static void CheckOutputs(List<GraphIssue> issues, ModuleModel module)
    {
        if (module.Outputs.IsEmpty)
            issues.Add(GraphIssue.Create(IssueCode.InvalidModuleOutputs, "The module declares no output.", module.Name));
        foreach (IGrouping<string, string> group in module.Outputs.GroupBy(x => x, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(group.Key))
                issues.Add(GraphIssue.Create(IssueCode.InvalidModuleOutputs, "Empty output name.", module.Name));
            else if (group.Key == BranchIds.Stuck)
                issues.Add(GraphIssue.Create(IssueCode.InvalidModuleOutputs, $"'{BranchIds.Stuck}' is implicit and cannot be declared.", module.Name, branch: group.Key));
            else if (group.Count() > 1)
                issues.Add(GraphIssue.Create(IssueCode.InvalidModuleOutputs, $"Output '{group.Key}' is declared twice.", module.Name, branch: group.Key));
        }
    }

    private static void CheckVariables(List<GraphIssue> issues, string? module, ImmutableArray<VariableDefinition> variables)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (VariableDefinition variable in variables)
        {
            if (!ParameterValues.IsIdentifier(variable.Name))
                issues.Add(GraphIssue.Create(IssueCode.InvalidVariable, $"'{variable.Name}' is not a valid variable name.", module, parameter: variable.Name));
            else if (!seen.Add(variable.Name))
                issues.Add(GraphIssue.Create(IssueCode.InvalidVariable, $"Variable '{variable.Name}' is declared twice.", module, parameter: variable.Name));
            if (variable.Default is JsonElement value
                && ParameterValues.Check(ParameterValues.ToParameterKind(variable.Type), value) is string error)
            {
                issues.Add(GraphIssue.Create(IssueCode.InvalidVariable, $"Default of '{variable.Name}': {error}.", module, parameter: variable.Name));
            }
        }
    }

    /// <summary>Checks one graph. Holds the per-graph lookups so they are not passed to every step.</summary>
    private sealed class Pass
    {
        private readonly GraphValidator _owner;
        private readonly ProjectModel _project;
        private readonly ModuleModel? _module;
        private readonly GraphModel _graph;
        private readonly List<GraphIssue> _issues;
        private readonly string? _moduleName;
        private readonly GraphLevel _level;
        private readonly Dictionary<string, GraphNode> _nodes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ICommandDefinition> _definitions = new(StringComparer.Ordinal);
        // Declared branches per node; a missing key means "unknown" (no definition or unresolved).
        private readonly Dictionary<string, IReadOnlyList<BranchDefinition>> _branches = new(StringComparer.Ordinal);
        private readonly HashSet<string> _variables = new(StringComparer.Ordinal);

        public Pass(GraphValidator owner, ProjectModel project, ModuleModel? module, List<GraphIssue> issues)
        {
            _owner = owner;
            _project = project;
            _module = module;
            _graph = module?.Graph ?? project.Graph;
            _issues = issues;
            _moduleName = module?.Name;
            _level = module is null ? GraphLevel.Project : GraphLevel.Module;
            _variables.UnionWith(project.Variables.Select(x => x.Name));
            if (module is not null)
                _variables.UnionWith(module.Variables.Select(x => x.Name));
        }

        public void Run()
        {
            CheckNodes();
            CheckEdges();
            CheckEntry();
            CheckLoops();
        }

        private void Add(IssueCode code, string message, string? nodeId = null, string? branch = null, string? parameter = null)
            => _issues.Add(GraphIssue.Create(code, message, _moduleName, nodeId, branch, parameter));

        private void CheckNodes()
        {
            foreach (GraphNode node in _graph.Nodes)
            {
                if (string.IsNullOrWhiteSpace(node.Id))
                {
                    Add(IssueCode.InvalidNodeId, "Node with an empty id.", node.Id);
                    continue;
                }
                if (!_nodes.TryAdd(node.Id, node))
                {
                    Add(IssueCode.InvalidNodeId, $"Node id '{node.Id}' is used twice.", node.Id);
                    continue;
                }
                if (!_owner._registry.TryGet(node.Type, out ICommandDefinition definition))
                {
                    Add(IssueCode.UnknownCommandType, $"Command type '{node.Type}' is not registered.", node.Id);
                    continue;
                }
                _definitions[node.Id] = definition;
                if ((definition.Levels & _level) == 0)
                    Add(IssueCode.NodeNotAllowedHere, $"'{node.Type}' cannot be used in the {(_module is null ? "project" : "module")} graph.", node.Id);

                CheckParameters(node, definition);
                if (definition.GetBranches(node, _project) is IReadOnlyList<BranchDefinition> branches)
                    _branches[node.Id] = branches;

                NodeValidationContext context = new() { Project = _project, Module = _module, Node = node };
                _issues.AddRange(definition.Validate(context));
            }
        }

        private void CheckParameters(GraphNode node, ICommandDefinition definition)
        {
            foreach (ParameterDefinition parameter in definition.Parameters)
            {
                if (!node.Parameters.TryGetValue(parameter.Name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
                {
                    if (parameter.Required && parameter.Default is null)
                        Add(IssueCode.MissingParameter, $"Required parameter '{parameter.Name}' has no value.", node.Id, parameter: parameter.Name);
                    continue;
                }
                if (ParameterValues.Check(parameter, value) is string error)
                {
                    Add(IssueCode.InvalidParameterValue, $"Parameter '{parameter.Name}': {error}.", node.Id, parameter: parameter.Name);
                    continue;
                }
                if (value.ValueKind == JsonValueKind.String && value.GetString() is string text)
                    CheckReference(node, parameter, text);
            }

            foreach (string name in node.Parameters.Keys)
            {
                if (!definition.Parameters.Any(x => x.Name == name))
                    Add(IssueCode.UnknownParameter, $"Parameter '{name}' is not declared by '{node.Type}'.", node.Id, parameter: name);
            }
        }

        private void CheckReference(GraphNode node, ParameterDefinition parameter, string text)
        {
            switch (parameter.Kind)
            {
                case ParameterKind.Module when !_project.Modules.ContainsKey(text):
                    Add(IssueCode.ModuleNotFound, $"Module '{text}' does not exist.", node.Id, parameter: parameter.Name);
                    break;
                case ParameterKind.Variable when !_variables.Contains(text):
                    Add(IssueCode.VariableNotDeclared, $"Variable '{text}' is not declared.", node.Id, parameter: parameter.Name);
                    break;
                case ParameterKind.Template when !ProjectFolder.IsSafeRelativePath(text):
                    Add(IssueCode.InvalidAssetPath, $"'{text}' must be a path inside the project folder (assets/...).", node.Id, parameter: parameter.Name);
                    break;
                case ParameterKind.Template when _owner._assetExists is not null && !_owner._assetExists(text):
                    Add(IssueCode.AssetNotFound, $"Template '{text}' does not exist.", node.Id, parameter: parameter.Name);
                    break;
            }
        }

        private void CheckEdges()
        {
            HashSet<(string, string)> seen = [];
            foreach (GraphEdge edge in _graph.Edges)
            {
                if (!_nodes.ContainsKey(edge.From) || !_nodes.ContainsKey(edge.To))
                {
                    string missing = _nodes.ContainsKey(edge.From) ? edge.To : edge.From;
                    Add(IssueCode.DanglingEdge, $"Edge {edge.From}.{edge.Branch} -> {edge.To} uses missing node '{missing}'.", edge.From, edge.Branch);
                    continue;
                }
                if (!seen.Add((edge.From, edge.Branch)))
                {
                    Add(IssueCode.DuplicateEdge, $"Branch '{edge.Branch}' of '{edge.From}' has more than one edge.", edge.From, edge.Branch);
                    continue;
                }
                if (_branches.TryGetValue(edge.From, out IReadOnlyList<BranchDefinition>? branches)
                    && !branches.Any(x => x.Id == edge.Branch))
                {
                    Add(IssueCode.UnknownBranch, $"'{_nodes[edge.From].Type}' has no branch '{edge.Branch}'.", edge.From, edge.Branch);
                }
            }

            foreach ((string nodeId, IReadOnlyList<BranchDefinition> branches) in _branches)
            {
                foreach (BranchDefinition branch in branches)
                {
                    if (!branch.UnconnectedMeansStuck && !seen.Contains((nodeId, branch.Id)))
                        Add(IssueCode.UnconnectedBranch, $"Branch '{branch.Id}' of '{nodeId}' is not connected.", nodeId, branch.Id);
                }
            }
        }

        private void CheckEntry()
        {
            List<string> entries = _definitions.Where(x => x.Value.Role == CommandRole.Entry).Select(x => x.Key).ToList();
            if (entries.Count == 0)
            {
                Add(IssueCode.MissingEntry, "The graph has no entry node.");
                return;
            }
            if (entries.Count > 1)
            {
                foreach (string id in entries.Skip(1))
                    Add(IssueCode.MultipleEntries, "The graph has more than one entry node.", id);
            }

            HashSet<string> reached = Reach(entries);
            foreach (GraphNode node in _graph.Nodes)
            {
                if (_nodes.TryGetValue(node.Id, out GraphNode? known) && ReferenceEquals(known, node) && !reached.Contains(node.Id))
                    Add(IssueCode.UnreachableNode, $"Node '{node.Id}' cannot be reached from the entry.", node.Id);
            }
        }

        /// <summary>
        /// A node can exit when it ends the graph, leaves through an unconnected branch (stuck or
        /// warning, reported elsewhere), has unknown branches, or leads to such a node. A cycle of
        /// nodes that cannot exit is reported once per strongly connected component.
        /// </summary>
        private void CheckLoops()
        {
            Dictionary<string, List<string>> successors = _nodes.Keys.ToDictionary(x => x, _ => new List<string>(), StringComparer.Ordinal);
            Dictionary<string, List<string>> predecessors = _nodes.Keys.ToDictionary(x => x, _ => new List<string>(), StringComparer.Ordinal);
            HashSet<string> canExit = new(StringComparer.Ordinal);
            HashSet<(string, string)> connected = [];

            foreach (GraphEdge edge in _graph.Edges)
            {
                connected.Add((edge.From, edge.Branch));
                if (!_nodes.ContainsKey(edge.From))
                    continue;
                if (!_nodes.ContainsKey(edge.To))
                {
                    canExit.Add(edge.From);
                    continue;
                }
                successors[edge.From].Add(edge.To);
                predecessors[edge.To].Add(edge.From);
            }

            foreach (string id in _nodes.Keys)
            {
                if (!_definitions.TryGetValue(id, out ICommandDefinition? definition)
                    || definition.Role == CommandRole.Terminal
                    || !_branches.TryGetValue(id, out IReadOnlyList<BranchDefinition>? branches)
                    || branches.Any(x => !connected.Contains((id, x.Id))))
                {
                    canExit.Add(id);
                }
            }

            Queue<string> queue = new(canExit);
            while (queue.TryDequeue(out string? id))
            {
                foreach (string previous in predecessors[id])
                {
                    if (canExit.Add(previous))
                        queue.Enqueue(previous);
                }
            }

            HashSet<string> reported = new(StringComparer.Ordinal);
            foreach (GraphNode node in _graph.Nodes)
            {
                string id = node.Id;
                if (!_nodes.ContainsKey(id) || canExit.Contains(id) || reported.Contains(id))
                    continue;
                // Nodes reachable in one step or more: the node is in a loop when it reaches itself.
                HashSet<string> forward = Reach(successors[id], successors);
                if (!forward.Contains(id))
                    continue; // Leads into a loop but is not part of one; the loop itself is reported.
                List<string> component = _graph.Nodes
                    .Select(x => x.Id)
                    .Where(x => forward.Contains(x) && Reach([x], successors).Contains(id))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                reported.UnionWith(component);
                Add(IssueCode.LoopWithoutExit, $"Loop without exit: {string.Join(" -> ", component)}.", id);
            }
        }

        private HashSet<string> Reach(IEnumerable<string> starts)
        {
            Dictionary<string, List<string>> successors = _nodes.Keys.ToDictionary(x => x, _ => new List<string>(), StringComparer.Ordinal);
            foreach (GraphEdge edge in _graph.Edges)
            {
                if (_nodes.ContainsKey(edge.From) && _nodes.ContainsKey(edge.To))
                    successors[edge.From].Add(edge.To);
            }
            return Reach(starts, successors);
        }

        /// <summary>Nodes reachable from <paramref name="starts"/>, the starts included.</summary>
        private static HashSet<string> Reach(IEnumerable<string> starts, Dictionary<string, List<string>> successors)
        {
            HashSet<string> seen = new(starts, StringComparer.Ordinal);
            Stack<string> stack = new(seen);
            while (stack.TryPop(out string? id))
            {
                foreach (string next in successors[id])
                {
                    if (seen.Add(next))
                        stack.Push(next);
                }
            }
            return seen;
        }
    }
}
