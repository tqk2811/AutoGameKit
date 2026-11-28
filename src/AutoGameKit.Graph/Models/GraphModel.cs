using System.Text.Json.Serialization;

namespace AutoGameKit.Graph.Models;

/// <summary>Nodes and edges of one graph (the project graph or the graph of one module).</summary>
public sealed class GraphModel
{
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<GraphNode> Nodes { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<GraphEdge> Edges { get; } = [];

    public GraphNode? FindNode(string id) => Nodes.Find(x => x.Id == id);

    public GraphEdge? FindEdge(string from, string branch) => Edges.Find(x => x.From == from && x.Branch == branch);

    public GraphModel Clone()
    {
        GraphModel clone = new();
        clone.Nodes.AddRange(Nodes.Select(x => x.Clone()));
        clone.Edges.AddRange(Edges);
        return clone;
    }
}
