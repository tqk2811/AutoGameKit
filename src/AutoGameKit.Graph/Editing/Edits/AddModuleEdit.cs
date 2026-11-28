using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Adds a module (with its graph, possibly empty).</summary>
public sealed class AddModuleEdit : GraphEdit
{
    private readonly ModuleModel _module;

    public AddModuleEdit(ModuleModel module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _module = module.Clone();
    }

    public override string Description => $"Add module '{_module.Name}'";

    public override void Apply(GraphEditContext context)
    {
        if (context.Project.Modules.ContainsKey(_module.Name))
            throw new GraphEditException($"Module '{_module.Name}' already exists.");
        context.Project.Modules[_module.Name] = _module.Clone();
    }

    public override void Revert(GraphEditContext context) => context.Project.Modules.Remove(_module.Name);
}
