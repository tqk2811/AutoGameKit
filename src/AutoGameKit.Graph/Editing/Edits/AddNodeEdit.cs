using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Adds a node. An empty <see cref="GraphNode.Id"/> gets a fresh id (<c>n1</c>, <c>n2</c>...);
/// the id is reported in <see cref="GraphEditContext.AddedNodes"/> (and <c>EditResult.AddedNodes</c>).
/// </summary>
public sealed class AddNodeEdit : GraphEdit
{
    private readonly string? _module;
    private readonly GraphNode _node;

    /// <param name="module">Module holding the node; null for the project graph.</param>
    public AddNodeEdit(string? module, GraphNode node)
    {
        _module = module;
        _node = node ?? throw new ArgumentNullException(nameof(node));
    }

    public override string Description
        => $"Add node{(string.IsNullOrEmpty(_node.Id) ? "" : $" '{_node.Id}'")} ({_node.Type}) to {DescribeScope(_module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        GraphModel graph = GetGraph(project, _module);
        GraphNode node = string.IsNullOrEmpty(_node.Id) ? _node with { Id = NewNodeId(graph) } : _node;
        if (graph.FindNode(node.Id) is not null)
            throw new GraphEditException($"Node '{node.Id}' already exists in {DescribeScope(_module)}.");
        context.ReportAddedNode(_module, node.Id);
        return project.WithGraph(_module, graph with { Nodes = graph.Nodes.Add(node) });
    }

    private static string NewNodeId(GraphModel graph)
    {
        int max = 0;
        foreach (GraphNode node in graph.Nodes)
        {
            if (node.Id.Length > 1 && node.Id[0] == 'n' && int.TryParse(node.Id.AsSpan(1), out int number) && number > max)
                max = number;
        }
        return $"n{max + 1}";
    }
}
