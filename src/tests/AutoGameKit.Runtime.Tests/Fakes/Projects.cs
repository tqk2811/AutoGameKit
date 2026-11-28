using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation;

namespace AutoGameKit.Runtime.Tests.Fakes;

/// <summary>Builds sample projects with the Graph model API.</summary>
internal static class Projects
{
    public static readonly CommandCatalog Catalog = CreateCatalog();

    private static CommandCatalog CreateCatalog()
    {
        CommandCatalog catalog = CommandCatalog.CreateDefault();
        catalog.RegisterAssembly(typeof(Projects).Assembly);
        return catalog;
    }

    public static GraphNode Node(string id, string type, params (string Name, object Value)[] parameters)
        => new()
        {
            Id = id,
            Type = type,
            Parameters = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal,
                parameters.Select(x => KeyValuePair.Create(x.Name, x.Value is JsonElement e ? e : JsonValues.From(x.Value)))),
        };

    public static GraphEdge Edge(string from, string branch, string to) => new() { From = from, Branch = branch, To = to };

    public static GraphModel Flow(GraphNode[] nodes, params GraphEdge[] edges) => new() { Nodes = [.. nodes], Edges = [.. edges] };

    public static ModuleModel Module(string name, GraphModel graph, params string[] outputs)
        => ModuleModel.Create(name) with { Graph = graph, Outputs = outputs.Length == 0 ? ["success", "failure"] : [.. outputs] };

    public static ProjectModel Project(GraphModel graph, params ModuleModel[] modules)
        => new() { Name = "Test", Graph = graph, Modules = ProjectModel.CreateModules(modules) };

    /// <summary>A project whose root graph calls one module "Main" (entry -> call -> return its result).</summary>
    public static ProjectModel WithMain(GraphModel main, params string[] outputs)
    {
        ModuleModel module = Module("Main", main, outputs);
        GraphModel root = Flow(
            [Node("start", "flow.entry"), Node("call", "flow.callModule", ("module", "Main")), Node("end", "flow.return", ("result", "done"))],
            Edge("start", "next", "call"));
        root = root with { Edges = root.Edges.AddRange(module.Outputs.Select(x => Edge("call", x, "end"))) };
        return Project(root, module);
    }

    public static CompiledProject Compile(ProjectModel project)
    {
        ProjectSnapshot snapshot = new() { Project = project, Report = new GraphValidator(Catalog.Commands).Validate(project), Revision = 1 };
        return CompiledProject.Compile(snapshot, Catalog.Commands);
    }

    public static ProjectSnapshot Snapshot(ProjectModel project)
        => new() { Project = project, Report = new GraphValidator(Catalog.Commands).Validate(project), Revision = 1 };
}
