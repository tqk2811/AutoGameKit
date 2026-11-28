using System.Text.Json.Nodes;
using AutoGameKit.Graph.Editing.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets a project setting; a null value removes it.</summary>
public sealed class SetSettingEdit : GraphEdit
{
    private readonly string _key;
    private readonly JsonNode? _value;
    private bool _hadOld;
    private JsonNode? _old;

    public SetSettingEdit(string key, JsonNode? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _key = key;
        _value = value?.DeepClone();
    }

    public override string Description => $"Set project setting '{_key}'";

    public override void Apply(GraphEditContext context)
    {
        _hadOld = context.Project.Settings.TryGetValue(_key, out _old);
        if (_value is null)
            context.Project.Settings.Remove(_key);
        else
            context.Project.Settings[_key] = _value.DeepClone();
    }

    public override void Revert(GraphEditContext context)
    {
        if (_hadOld)
            context.Project.Settings[_key] = _old;
        else
            context.Project.Settings.Remove(_key);
    }
}
