using System.Text.Json;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Tests.Fakes;

/// <summary>Short ways for tests to derive changed copies of the immutable model.</summary>
internal static class ModelChanges
{
    public static ProjectModel EditGraph(this ProjectModel project, string? module, Func<GraphModel, GraphModel> change)
        => project.WithGraph(module, change(project.GetGraph(module)));

    public static ProjectModel EditModule(this ProjectModel project, string module, Func<ModuleModel, ModuleModel> change)
        => project.WithModule(change(project.Modules[module]));

    public static GraphModel AddNodes(this GraphModel graph, params GraphNode[] nodes)
        => graph with { Nodes = graph.Nodes.AddRange(nodes) };

    public static GraphModel AddEdges(this GraphModel graph, params GraphEdge[] edges)
        => graph with { Edges = graph.Edges.AddRange(edges) };

    public static GraphModel RemoveNodes(this GraphModel graph, Predicate<GraphNode> match)
        => graph with { Nodes = graph.Nodes.RemoveAll(match) };

    public static GraphModel RemoveEdges(this GraphModel graph, Predicate<GraphEdge> match)
        => graph with { Edges = graph.Edges.RemoveAll(match) };

    public static GraphModel UpdateNode(this GraphModel graph, string id, Func<GraphNode, GraphNode> change)
    {
        GraphNode node = graph.FindNode(id) ?? throw new KeyNotFoundException(id);
        return graph with { Nodes = graph.Nodes.Replace(node, change(node)) };
    }

    /// <summary>Sets a parameter from a CLR value (null removes it).</summary>
    public static GraphModel SetParameter(this GraphModel graph, string id, string name, object? value)
        => graph.UpdateNode(id, x => x with
        {
            Parameters = value is null ? x.Parameters.Remove(name) : x.Parameters.SetItem(name, ToElement(value)),
        });

    public static JsonElement ToElement(object value) => value is JsonElement element ? element : JsonValues.From(value);
}
