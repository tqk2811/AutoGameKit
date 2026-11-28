using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Changes the description and outputs of a module. Removing an output still used by an edge of a
/// calling node is rejected by the validator (unknown branch): disconnect first, or use a
/// <see cref="CompositeEdit"/>.
/// </summary>
public sealed class UpdateModuleEdit(string name, string? description, IReadOnlyList<string> outputs) : GraphEdit
{
    private readonly List<string> _outputs = [.. outputs];
    private string? _oldDescription;
    private List<string> _oldOutputs = [];

    public override string Description => $"Update module '{name}'";

    public override void Apply(GraphEditContext context)
    {
        ModuleModel module = GetModule(context, name);
        _oldDescription = module.Description;
        _oldOutputs = [.. module.Outputs];
        module.Description = description;
        module.Outputs.Clear();
        module.Outputs.AddRange(_outputs);
    }

    public override void Revert(GraphEditContext context)
    {
        ModuleModel module = GetModule(context, name);
        module.Description = _oldDescription;
        module.Outputs.Clear();
        module.Outputs.AddRange(_oldOutputs);
    }
}
