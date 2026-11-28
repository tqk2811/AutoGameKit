using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Adds a module (with its graph, possibly empty).</summary>
public sealed class AddModuleEdit : GraphEdit
{
    private readonly ModuleModel _module;

    public AddModuleEdit(ModuleModel module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
    }

    public override string Description => $"Add module '{_module.Name}'";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        if (!ModuleNames.IsValid(_module.Name))
            throw new GraphEditException($"'{_module.Name}' cannot be used as a module name (it is also a file name).");
        if (project.Modules.ContainsKey(_module.Name))
            throw new GraphEditException($"Module '{_module.Name}' already exists.");
        return project.WithModule(_module);
    }
}
