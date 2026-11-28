using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoGameKit.Editor.Services;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Editing;
using AutoGameKit.Graph.Editing.Edits;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Storage;
using AutoGameKit.Graph.Validation.Models;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace AutoGameKit.Editor.Mcp;

/// <summary>
/// MCP tools reading and editing the project open in the Editor (Plan 8.2). Every change is an
/// <see cref="IGraphEdit"/> run through the same <see cref="GraphDocument"/> as the Editor: same validator, same
/// undo history (the user can undo an agent's change), author recorded as an agent. Results are JSON text.
/// A <c>module</c> argument left empty means the project graph.
/// </summary>
[McpServerToolType]
public sealed class GraphTools(EditorSession session)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Readable for the agent (quotes and Vietnamese not escaped); the result is JSON text, not HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [McpServerTool(Name = "get_project", ReadOnly = true), Description("Project summary: name, folder, revision, unsaved changes, modules with their outputs, issue counts.")]
    public string GetProject()
    {
        GraphDocument document = session.RequireDocument();
        ProjectSnapshot snapshot = document.Current;
        ProjectModel project = snapshot.Project;
        return Serialize(new
        {
            project.Name,
            project.Description,
            folder = document.Folder?.RootPath,
            snapshot.Revision,
            dirty = document.IsDirty,
            canUndo = document.CanUndo,
            canRedo = document.CanRedo,
            projectGraph = new { nodes = project.Graph.Nodes.Length, edges = project.Graph.Edges.Length },
            modules = project.Modules.Values.Select(x => new
            {
                x.Name,
                x.Description,
                outputs = x.Outputs,
                nodes = x.Graph.Nodes.Length,
                edges = x.Graph.Edges.Length,
            }),
            settings = project.Settings,
            errors = snapshot.Report.Errors.Count(),
            warnings = snapshot.Report.Warnings.Count(),
            blocking = snapshot.Report.HasBlocking,
        });
    }

    [McpServerTool(Name = "list_modules", ReadOnly = true), Description("Names, descriptions and outputs (result branches) of every module.")]
    public string ListModules()
        => Serialize(Project().Modules.Values.Select(x => new { x.Name, x.Description, outputs = x.Outputs, nodes = x.Graph.Nodes.Length }));

    [McpServerTool(Name = "get_graph", ReadOnly = true), Description("Nodes (id, type, title, position, parameters) and edges (from, branch, to) of a graph, with its issues.")]
    public string GetGraph([Description("Module name; empty = project graph.")] string? module = null)
    {
        ProjectSnapshot snapshot = session.RequireDocument().Current;
        module = Scope(module);
        GraphModel graph = GetGraphOf(snapshot.Project, module);
        return Serialize(new
        {
            module,
            nodes = graph.Nodes.Select(DescribeNode),
            edges = graph.Edges.Select(x => new { x.From, x.Branch, x.To }),
            issues = snapshot.Report.For(module).Select(DescribeIssue),
        });
    }

    [McpServerTool(Name = "get_node", ReadOnly = true), Description("One node with its output branches (and where they go) and its issues.")]
    public string GetNode([Description("Node id.")] string nodeId, [Description("Module name; empty = project graph.")] string? module = null)
    {
        ProjectSnapshot snapshot = session.RequireDocument().Current;
        module = Scope(module);
        GraphModel graph = GetGraphOf(snapshot.Project, module);
        GraphNode node = graph.FindNode(nodeId) ?? throw new McpException($"Node '{nodeId}' does not exist.");
        session.Registry.TryGet(node.Type, out ICommandDefinition definition);
        IReadOnlyList<BranchDefinition> branches = definition?.GetBranches(node, snapshot.Project) ?? [];
        return Serialize(new
        {
            node = DescribeNode(node),
            command = definition?.DisplayName,
            branches = branches.Select(x => new { x.Id, x.DisplayName, x.UnconnectedMeansStuck, to = graph.FindEdge(node.Id, x.Id)?.To }),
            issues = snapshot.Report.For(module).Where(x => x.NodeId == nodeId).Select(DescribeIssue),
        });
    }

    [McpServerTool(Name = "list_commands", ReadOnly = true), Description("Command types that can be placed as nodes: id, name, group, allowed levels, parameters (kind, required, default, enum values) and fixed branches.")]
    public string ListCommands([Description("'project' or 'module' to keep only the commands allowed there; empty = all.")] string? level = null)
    {
        GraphLevel? filter = level?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "project" => GraphLevel.Project,
            "module" => GraphLevel.Module,
            _ => throw new McpException("level must be 'project', 'module' or empty."),
        };
        ProjectModel project = session.Document?.Current.Project ?? new ProjectModel { Name = "" };
        return Serialize(session.Registry.Definitions
            .Where(x => filter is null || x.Levels.HasFlag(filter.Value))
            .Select(x => new
            {
                type = x.TypeId,
                name = x.DisplayName,
                x.Group,
                x.Description,
                levels = x.Levels.ToString(),
                role = x.Role.ToString(),
                parameters = x.Parameters.Select(p => new
                {
                    p.Name,
                    p.DisplayName,
                    kind = p.Kind.ToString(),
                    p.Required,
                    p.Default,
                    p.EnumValues,
                    p.Description,
                }),
                branches = x.GetBranches(new GraphNode { Id = "x", Type = x.TypeId }, project)?.Select(b => b.Id),
            }));
    }

    [McpServerTool(Name = "validate", ReadOnly = true), Description("Issues of the project (unconnected branches, missing parameters, loops without exit...). Blocking issues prevent running.")]
    public string Validate([Description("Module name to filter on; empty = every issue.")] string? module = null)
    {
        ValidationReport report = session.RequireDocument().Current.Report;
        IEnumerable<GraphIssue> issues = string.IsNullOrWhiteSpace(module) ? report.Issues : report.For(module);
        return Serialize(new { blocking = report.HasBlocking, issues = issues.Select(DescribeIssue) });
    }

    [McpServerTool(Name = "add_module"), Description("Adds a module (sub-graph with an entry node). Optionally places a node calling it in the project graph.")]
    public string AddModule(
        [Description("Module name (also its file name).")] string name,
        [Description("Description.")] string? description = null,
        [Description("Result branches; default success, failure.")] string[]? outputs = null,
        [Description("Also add a call node in the project graph.")] bool addCallNode = true,
        double x = 0, double y = 0)
    {
        ModuleModel module = ModuleModel.Create(name) with { Description = description };
        if (outputs is { Length: > 0 })
            module = module with { Outputs = [.. outputs] };
        module = module with
        {
            Graph = new GraphModel { Nodes = [new GraphNode { Id = "start", Type = Graph.Commands.BuiltIn.EntryCommand.Id }] },
        };
        List<IGraphEdit> edits = [new AddModuleEdit(module)];
        if (addCallNode)
        {
            GraphNode call = new() { Id = "", Type = Graph.Commands.BuiltIn.CallModuleCommand.Id, Position = new NodePosition(x, y) };
            call = call with { Parameters = call.Parameters.Add(Graph.Commands.BuiltIn.CallModuleCommand.ModuleParameter, Graph.Helpers.JsonValues.From(name)) };
            edits.Add(new AddNodeEdit(null, call));
        }
        return Execute(edits.Count == 1 ? edits[0] : new CompositeEdit($"Add module '{name}'", edits));
    }

    [McpServerTool(Name = "update_module"), Description("Sets the description and the outputs (result branches) of a module.")]
    public string UpdateModule(string name, string[] outputs, string? description = null)
        => Execute(new UpdateModuleEdit(name, description, outputs));

    [McpServerTool(Name = "rename_module"), Description("Renames a module and updates the nodes calling it.")]
    public string RenameModule(string oldName, string newName) => Execute(new RenameModuleEdit(oldName, newName));

    [McpServerTool(Name = "remove_module", Destructive = true), Description("Removes a module (call nodes stay and become invalid).")]
    public string RemoveModule(string name) => Execute(new RemoveModuleEdit(name));

    [McpServerTool(Name = "add_node"), Description("Adds a node of a command type. Returns the new node id.")]
    public string AddNode(
        [Description("Command type id (see list_commands).")] string type,
        double x = 0, double y = 0,
        [Description("Title shown instead of the command name.")] string? title = null,
        [Description("Parameter values as a JSON object, e.g. {\"template\":\"assets/ok.png\"}.")] JsonElement? parameters = null,
        [Description("Node id; empty = generated.")] string? id = null,
        [Description("Module name; empty = project graph.")] string? module = null)
    {
        module = Scope(module);
        if (!session.Registry.TryGet(type, out ICommandDefinition definition))
            throw new McpException($"Command type '{type}' is not registered (see list_commands).");
        GraphNode node = new() { Id = id ?? "", Type = type, Title = title, Position = new NodePosition(x, y) };
        foreach (ParameterDefinition parameter in definition.Parameters)
        {
            if (parameter.Default is JsonElement value)
                node = node with { Parameters = node.Parameters.SetItem(parameter.Name, value) };
        }
        foreach ((string key, JsonElement? value) in ReadObject(parameters))
        {
            node = node with
            {
                Parameters = value is JsonElement set ? node.Parameters.SetItem(key, set.Clone()) : node.Parameters.Remove(key),
            };
        }
        return Execute(new AddNodeEdit(module, node));
    }

    [McpServerTool(Name = "update_node"), Description("Changes the title and/or parameters of a node. Parameters are merged; a null value removes the parameter.")]
    public string UpdateNode(
        string nodeId,
        [Description("New title; empty string clears it; omitted = unchanged.")] string? title = null,
        [Description("Parameters to set, as a JSON object.")] JsonElement? parameters = null,
        [Description("Module name; empty = project graph.")] string? module = null)
    {
        module = Scope(module);
        List<IGraphEdit> edits = [];
        if (title is not null)
            edits.Add(new SetNodeTitleEdit(module, nodeId, title.Length == 0 ? null : title));
        foreach ((string key, JsonElement? value) in ReadObject(parameters))
            edits.Add(new SetParameterEdit(module, nodeId, key, value));
        if (edits.Count == 0)
            throw new McpException("Nothing to change: give a title or parameters.");
        return Execute(edits.Count == 1 ? edits[0] : new CompositeEdit($"Update node '{nodeId}'", edits));
    }

    [McpServerTool(Name = "move_node"), Description("Moves a node in the canvas.")]
    public string MoveNode(string nodeId, double x, double y, [Description("Module name; empty = project graph.")] string? module = null)
        => Execute(new MoveNodeEdit(Scope(module), nodeId, new NodePosition(x, y)));

    [McpServerTool(Name = "remove_node", Destructive = true), Description("Removes a node and its edges.")]
    public string RemoveNode(string nodeId, [Description("Module name; empty = project graph.")] string? module = null) => Execute(new RemoveNodeEdit(Scope(module), nodeId));

    [McpServerTool(Name = "connect"), Description("Connects the output branch of a node to another node (replaces the edge of that branch).")]
    public string Connect(
        [Description("Source node id.")] string from,
        [Description("Branch id of the source (see get_node).")] string branch,
        [Description("Target node id.")] string to,
        [Description("Module name; empty = project graph.")] string? module = null)
        => Execute(new ConnectEdit(Scope(module), from, branch, to));

    [McpServerTool(Name = "disconnect"), Description("Removes the edge leaving a branch.")]
    public string Disconnect(string from, string branch, [Description("Module name; empty = project graph.")] string? module = null) => Execute(new DisconnectEdit(Scope(module), from, branch));

    [McpServerTool(Name = "undo"), Description("Undoes the last change, whoever made it (user or agent).")]
    public string Undo() => Describe(Write(document => document.Undo(Author())));

    [McpServerTool(Name = "redo"), Description("Redoes the last undone change.")]
    public string Redo() => Describe(Write(document => document.Redo(Author())));

    [McpServerTool(Name = "save_project"), Description("Saves the project to its folder.")]
    public string SaveProject()
    {
        GraphDocument document = Write(document =>
        {
            document.Save();
            return document;
        });
        return Serialize(new { saved = true, folder = document.Folder?.RootPath, document.Current.Revision });
    }

    [McpServerTool(Name = "get_history", ReadOnly = true), Description("Latest changes with their author (human or agent).")]
    public string GetHistory(int limit = 30)
        => Serialize(session.RequireDocument().History.TakeLast(Math.Clamp(limit, 1, 500))
            .Select(x => new { x.Revision, action = x.Action.ToString(), x.Description, author = x.Author.ToString(), x.Timestamp }));

    [McpServerTool(Name = "list_assets", ReadOnly = true), Description("Template images in assets/ (paths relative to the project folder, as used by parameters).")]
    public string ListAssets()
    {
        ProjectFolder folder = session.RequireDocument().Folder ?? throw new McpException("The project is not saved in a folder.");
        string assets = Path.Combine(folder.RootPath, ProjectFolder.AssetsDirectoryName);
        if (!Directory.Exists(assets))
            return Serialize(Array.Empty<string>());
        return Serialize(Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(folder.RootPath, x).Replace('\\', '/'))
            .Order(StringComparer.OrdinalIgnoreCase));
    }

    internal static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    private static EditAuthor Author() => EditAuthor.Agent("mcp");

    private static string? Scope(string? module) => string.IsNullOrWhiteSpace(module) ? null : module.Trim();

    private ProjectModel Project() => session.RequireDocument().Current.Project;

    private static GraphModel GetGraphOf(ProjectModel project, string? module)
    {
        try
        {
            return project.GetGraph(module);
        }
        catch (KeyNotFoundException ex)
        {
            throw new McpException(ex.Message);
        }
    }

    private string Execute(IGraphEdit edit) => Describe(Write(document => document.Execute(edit, Author())));

    /// <summary>Every agent write goes through here: refused while the Editor is asking the user or closing.</summary>
    private T Write<T>(Func<GraphDocument, T> write)
    {
        try
        {
            return session.RunAgentEdit(write);
        }
        catch (EditorBusyException ex)
        {
            throw new McpException(ex.Message);
        }
    }

    private static string Describe(EditResult result)
    {
        if (!result.Applied)
            throw new McpException(result.Error ?? "The change was not applied.");
        return Serialize(new
        {
            applied = true,
            revision = result.Snapshot.Revision,
            change = result.Record?.Description,
            addedNodes = result.AddedNodes.Select(x => new { x.Module, x.NodeId }),
            result.Warnings,
            introducedIssues = result.IntroducedIssues.Select(DescribeIssue),
            blocking = result.Report.HasBlocking,
        });
    }

    private static object DescribeNode(GraphNode node) => new
    {
        node.Id,
        node.Type,
        node.Title,
        x = node.Position.X,
        y = node.Position.Y,
        parameters = node.Parameters,
    };

    private static object DescribeIssue(GraphIssue issue) => new
    {
        code = issue.Code.ToString(),
        severity = issue.Severity.ToString(),
        issue.IsBlocking,
        issue.Module,
        issue.NodeId,
        issue.Branch,
        issue.Parameter,
        issue.Message,
    };

    private static IEnumerable<(string Key, JsonElement? Value)> ReadObject(JsonElement? parameters)
    {
        if (parameters is not JsonElement element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            yield break;
        // Some clients send the object as a JSON string.
        if (element.ValueKind == JsonValueKind.String)
        {
            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(element.GetString() ?? "");
            }
            catch (JsonException ex)
            {
                throw new McpException($"parameters is not valid JSON: {ex.Message}");
            }
            element = JsonSerializer.SerializeToElement(parsed);
        }
        if (element.ValueKind != JsonValueKind.Object)
            throw new McpException("parameters must be a JSON object.");
        foreach (JsonProperty property in element.EnumerateObject())
            yield return (property.Name, property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.Clone());
    }
}
