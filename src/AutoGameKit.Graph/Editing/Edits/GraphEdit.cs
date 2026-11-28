using System.Collections.Immutable;
using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Base of the built-in edits: lookups that throw <see cref="GraphEditException"/>.</summary>
public abstract class GraphEdit : IGraphEdit
{
    public abstract string Description { get; }

    public abstract ProjectModel Apply(ProjectModel project, GraphEditContext context);

    public override string ToString() => Description;

    /// <summary>"project" or "module 'X'", for descriptions.</summary>
    protected static string DescribeScope(string? module) => module is null ? "project" : $"module '{module}'";

    protected static GraphModel GetGraph(ProjectModel project, string? module)
        => module is null ? project.Graph : GetModule(project, module).Graph;

    protected static ModuleModel GetModule(ProjectModel project, string name)
        => project.Modules.TryGetValue(name, out ModuleModel? module)
            ? module
            : throw new GraphEditException($"Module '{name}' does not exist.");

    /// <summary>Index of the node in its graph; throws when it does not exist.</summary>
    protected static int GetNodeIndex(GraphModel graph, string nodeId, string? module)
    {
        for (int i = 0; i < graph.Nodes.Length; i++)
        {
            if (graph.Nodes[i].Id == nodeId)
                return i;
        }
        throw new GraphEditException($"Node '{nodeId}' does not exist in {DescribeScope(module)}.");
    }

    /// <summary>Index of the edge of (<paramref name="from"/>, <paramref name="branch"/>), or -1.</summary>
    protected static int FindEdgeIndex(GraphModel graph, string from, string branch)
    {
        for (int i = 0; i < graph.Edges.Length; i++)
        {
            if (graph.Edges[i].From == from && graph.Edges[i].Branch == branch)
                return i;
        }
        return -1;
    }

    /// <summary>Replaces one node of a graph through <paramref name="change"/>.</summary>
    protected static ProjectModel UpdateNode(ProjectModel project, string? module, string nodeId, Func<GraphNode, GraphNode> change)
    {
        GraphModel graph = GetGraph(project, module);
        int index = GetNodeIndex(graph, nodeId, module);
        GraphNode node = graph.Nodes[index];
        GraphNode changed = change(node);
        // Nothing changed: return the same project so the document sees a no-op edit.
        if (changed == node)
            return project;
        return project.WithGraph(module, graph with { Nodes = graph.Nodes.SetItem(index, changed) });
    }

    protected static ImmutableArray<VariableDefinition> GetVariables(ProjectModel project, string? module)
        => module is null ? project.Variables : GetModule(project, module).Variables;

    protected static ProjectModel WithVariables(ProjectModel project, string? module, ImmutableArray<VariableDefinition> variables)
        => module is null
            ? project with { Variables = variables }
            : project.WithModule(GetModule(project, module) with { Variables = variables });
}
