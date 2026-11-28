using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Adds, replaces or (with a null <paramref name="variable"/>) removes the variable named
/// <paramref name="name"/> of the project (<paramref name="module"/> null) or of a module.
/// </summary>
public sealed class SetVariableEdit(string? module, string name, VariableDefinition? variable) : GraphEdit
{
    private readonly VariableDefinition? _variable = variable?.DeepCopy();
    private int _index = -1;
    private VariableDefinition? _old;

    public override string Description => _variable is null
        ? $"Remove variable '{name}' from {DescribeScope(module)}"
        : $"Set variable '{name}' of {DescribeScope(module)}";

    public override void Apply(GraphEditContext context)
    {
        List<VariableDefinition> variables = GetVariables(context, module);
        _index = variables.FindIndex(x => x.Name == name);
        _old = _index >= 0 ? variables[_index] : null;
        if (_variable is null)
        {
            if (_index < 0)
                throw new GraphEditException($"Variable '{name}' does not exist in {DescribeScope(module)}.");
            variables.RemoveAt(_index);
        }
        else if (_index >= 0)
        {
            variables[_index] = _variable.DeepCopy();
        }
        else
        {
            variables.Add(_variable.DeepCopy());
        }
    }

    public override void Revert(GraphEditContext context)
    {
        List<VariableDefinition> variables = GetVariables(context, module);
        if (_old is null)
            variables.RemoveAt(variables.FindLastIndex(x => x.Name == _variable!.Name));
        else if (_variable is null)
            variables.Insert(_index, _old);
        else
            variables[_index] = _old;
    }
}
