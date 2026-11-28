using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using System.Text.Json;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Compilation.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Compilation;

/// <summary>
/// One graph (the project graph or a module) prepared for Runtime: compiled nodes by id and the next node
/// of every (node, branch) in frozen lookups. Immutable and thread-safe; every device run of the
/// same revision shares it.
/// </summary>
public sealed class CompiledGraph
{
    private readonly FrozenDictionary<EdgeKey, string> _next;

    private CompiledGraph(string? module, GraphModel graph, FrozenDictionary<string, CompiledNode> nodes,
        FrozenDictionary<EdgeKey, string> next, string? entryNodeId)
    {
        Module = module;
        Graph = graph;
        Nodes = nodes;
        _next = next;
        EntryNodeId = entryNodeId;
    }

    /// <summary>Module name; null for the project graph.</summary>
    public string? Module { get; }

    /// <summary>The graph this was compiled from.</summary>
    public GraphModel Graph { get; }

    public FrozenDictionary<string, CompiledNode> Nodes { get; }

    /// <summary>The node whose command has <see cref="CommandRole.Entry"/>; null when there is none.</summary>
    public string? EntryNodeId { get; }

    /// <summary>Node the branch leads to; false when the branch is not connected.</summary>
    public bool TryGetNext(string from, string branch, [NotNullWhen(true)] out string? to)
        => _next.TryGetValue(new EdgeKey(from, branch), out to);

    internal static CompiledGraph Compile(string? module, GraphModel graph, CommandRegistry registry)
    {
        Dictionary<string, CompiledNode> nodes = new(StringComparer.Ordinal);
        string? entry = null;
        foreach (GraphNode node in graph.Nodes)
        {
            if (nodes.ContainsKey(node.Id))
                continue;
            ICommandDefinition definition = registry.Get(node.Type);
            nodes.Add(node.Id, new CompiledNode(node, definition, WithDefaults(node, definition)));
            if (entry is null && definition.Role == CommandRole.Entry)
                entry = node.Id;
        }

        // First edge wins; a valid graph has one edge per branch anyway.
        Dictionary<EdgeKey, string> next = [];
        foreach (GraphEdge edge in graph.Edges)
            next.TryAdd(new EdgeKey(edge.From, edge.Branch), edge.To);

        return new CompiledGraph(module, graph, nodes.ToFrozenDictionary(StringComparer.Ordinal), next.ToFrozenDictionary(), entry);
    }

    // The node's values, then the default of every declared parameter the node leaves out.
    private static FrozenDictionary<string, JsonElement> WithDefaults(GraphNode node, ICommandDefinition definition)
    {
        Dictionary<string, JsonElement> values = new(StringComparer.Ordinal);
        foreach ((string name, JsonElement value) in node.Parameters)
        {
            if (value.ValueKind != JsonValueKind.Null)
                values[name] = value;
        }
        foreach (ParameterDefinition parameter in definition.Parameters)
        {
            if (!values.ContainsKey(parameter.Name) && parameter.Default is JsonElement fallback)
                values[parameter.Name] = fallback;
        }
        return values.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
