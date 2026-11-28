using System.Collections.Immutable;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Adds, replaces or (with a null <paramref name="variable"/>) removes the variable named
/// <paramref name="name"/> of the project (<paramref name="module"/> null) or of a module.
/// </summary>
public sealed class SetVariableEdit(string? module, string name, VariableDefinition? variable) : GraphEdit
{
    public override string Description => variable is null
        ? $"Remove variable '{name}' from {DescribeScope(module)}"
        : $"Set variable '{name}' of {DescribeScope(module)}";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        ImmutableArray<VariableDefinition> variables = GetVariables(project, module);
        int index = -1;
        for (int i = 0; i < variables.Length && index < 0; i++)
        {
            if (variables[i].Name == name)
                index = i;
        }

        if (variable is null)
        {
            if (index < 0)
                throw new GraphEditException($"Variable '{name}' does not exist in {DescribeScope(module)}.");
            return WithVariables(project, module, variables.RemoveAt(index));
        }
        return WithVariables(project, module, index >= 0 ? variables.SetItem(index, variable) : variables.Add(variable));
    }
}
