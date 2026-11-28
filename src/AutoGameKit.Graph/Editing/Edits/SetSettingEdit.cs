using System.Text.Json;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Sets a project setting; a null value removes it.</summary>
public sealed class SetSettingEdit : GraphEdit
{
    private readonly string _key;
    private readonly JsonElement? _value;

    public SetSettingEdit(string key, JsonElement? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _key = key;
        _value = value?.Clone();
    }

    public override string Description => $"Set project setting '{_key}'";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
        => project with
        {
            Settings = _value is JsonElement value ? project.Settings.SetItem(_key, value) : project.Settings.Remove(_key),
        };
}
