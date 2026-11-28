using System.Text.Json;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets a parameter of a node; a null value removes it (the default applies).</summary>
public sealed class SetParameterEdit : GraphEdit
{
    private readonly string? _module;
    private readonly string _nodeId;
    private readonly string _name;
    private readonly JsonElement? _value;

    public SetParameterEdit(string? module, string nodeId, string name, JsonElement? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _module = module;
        _nodeId = nodeId;
        _name = name;
        // Detached copy: the caller's JsonDocument may be disposed after the call.
        _value = value?.Clone();
    }

    public override string Description => $"Set parameter '{_name}' of node '{_nodeId}' in {DescribeScope(_module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
        => UpdateNode(project, _module, _nodeId, x => x with
        {
            Parameters = _value is JsonElement value ? x.Parameters.SetItem(_name, value) : x.Parameters.Remove(_name),
        });
}
