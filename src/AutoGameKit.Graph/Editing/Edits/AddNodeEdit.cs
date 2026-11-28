using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Adds a node. An empty <see cref="GraphNode.Id"/> gets a fresh id (<c>n1</c>, <c>n2</c>...) on the
/// first apply, kept for redo; read it back from <see cref="NodeId"/>.
/// </summary>
public sealed class AddNodeEdit : GraphEdit
{
    private readonly string? _module;
    private readonly GraphNode _node;

    /// <param name="module">Module holding the node; null for the project graph.</param>
    public AddNodeEdit(string? module, GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _module = module;
        _node = node.Clone();
    }

    public string NodeId => _node.Id;

    public override string Description => $"Add node '{_node.Id}' ({_node.Type}) to {DescribeScope(_module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphModel graph = GetGraph(context, _module);
        if (string.IsNullOrEmpty(_node.Id))
            _node.Id = NewNodeId(graph);
        if (graph.FindNode(_node.Id) is not null)
            throw new GraphEditException($"Node '{_node.Id}' already exists in {DescribeScope(_module)}.");
        graph.Nodes.Add(_node.Clone());
    }

    public override void Revert(GraphEditContext context)
        => GetGraph(context, _module).Nodes.RemoveAll(x => x.Id == _node.Id);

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
