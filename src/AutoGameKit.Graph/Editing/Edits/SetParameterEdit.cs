using System.Text.Json.Nodes;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets a parameter of a node; a null value removes it (the default applies).</summary>
public sealed class SetParameterEdit : GraphEdit
{
    private readonly string? _module;
    private readonly string _nodeId;
    private readonly string _name;
    private readonly JsonNode? _value;
    private bool _hadOld;
    private JsonNode? _old;

    public SetParameterEdit(string? module, string nodeId, string name, JsonNode? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _module = module;
        _nodeId = nodeId;
        _name = name;
        _value = value?.DeepClone();
    }

    public override string Description => $"Set parameter '{_name}' of node '{_nodeId}' in {DescribeScope(_module)}";

    public override void Apply(GraphEditContext context)
    {
        GraphNode node = GetNode(GetGraph(context, _module), _nodeId, _module);
        _hadOld = node.Parameters.TryGetValue(_name, out _old);
        if (_value is null)
            node.Parameters.Remove(_name);
        else
            node.Parameters[_name] = _value.DeepClone();
    }

    public override void Revert(GraphEditContext context)
    {
        GraphNode node = GetNode(GetGraph(context, _module), _nodeId, _module);
        if (_hadOld)
            node.Parameters[_name] = _old;
        else
            node.Parameters.Remove(_name);
    }
}
