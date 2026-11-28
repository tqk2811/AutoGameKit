using System.Collections.Immutable;
using System.Text.Json;

namespace AutoGameKit.Graph.Models;

/// <summary>Nodes and edges of one graph (the project graph or the graph of one module). Immutable.</summary>
public sealed record GraphModel
{
    public static GraphModel Empty { get; } = new();

    public ImmutableArray<GraphNode> Nodes { get; init; } = [];

    public ImmutableArray<GraphEdge> Edges { get; init; } = [];

    /// <summary>Unknown JSON properties of the file, kept so a save does not drop them.</summary>
    public ImmutableSortedDictionary<string, JsonElement> ExtensionData
    {
        get;
        init => field = ModelDefaults.Normalize(value);
    } = ModelDefaults.EmptyJsonMap;

    public GraphNode? FindNode(string id)
    {
        foreach (GraphNode node in Nodes)
        {
            if (node.Id == id)
                return node;
        }
        return null;
    }

    public GraphEdge? FindEdge(string from, string branch)
    {
        foreach (GraphEdge edge in Edges)
        {
            if (edge.From == from && edge.Branch == branch)
                return edge;
        }
        return null;
    }
}
