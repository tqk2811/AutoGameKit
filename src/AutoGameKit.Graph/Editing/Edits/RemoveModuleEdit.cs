using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Removes a module. Nodes calling it stay and are reported as <c>ModuleNotFound</c>, so the user
/// sees what to fix instead of losing those nodes.
/// </summary>
public sealed class RemoveModuleEdit(string name) : GraphEdit
{
    private ModuleModel? _removed;

    public override string Description => $"Remove module '{name}'";

    public override void Apply(GraphEditContext context)
    {
        _removed = GetModule(context, name);
        context.Project.Modules.Remove(name);
    }

    public override void Revert(GraphEditContext context) => context.Project.Modules[_removed!.Name] = _removed;
}
