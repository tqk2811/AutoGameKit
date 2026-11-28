using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Removes a module. Nodes calling it stay and are reported as <c>ModuleNotFound</c>, so the user
/// sees what to fix instead of losing those nodes.
/// </summary>
public sealed class RemoveModuleEdit(string name) : GraphEdit
{
    public override string Description => $"Remove module '{name}'";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        ModuleModel module = GetModule(project, name);
        return project with { Modules = project.Modules.Remove(module.Name) };
    }
}
