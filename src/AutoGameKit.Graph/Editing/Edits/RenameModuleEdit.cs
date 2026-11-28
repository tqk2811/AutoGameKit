using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Renames a module and updates every parameter of kind <see cref="ParameterKind.Module"/> that
/// names it, in the project graph and in all modules.
/// </summary>
public sealed class RenameModuleEdit(string oldName, string newName) : GraphEdit
{
    private string _actualOldName = "";
    private List<(GraphNode Node, string Parameter, JsonNode? Old)> _updated = [];

    public override string Description => $"Rename module '{oldName}' to '{newName}'";

    public override void Apply(GraphEditContext context)
    {
        ModuleModel module = GetModule(context, oldName);
        bool caseOnly = string.Equals(module.Name, newName, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && context.Project.Modules.ContainsKey(newName))
            throw new GraphEditException($"Module '{newName}' already exists.");

        _actualOldName = module.Name;
        context.Project.Modules.Remove(module.Name);
        module.Name = newName;
        context.Project.Modules[newName] = module;

        _updated = [];
        IEnumerable<GraphModel> graphs = context.Project.Modules.Values.Select(x => x.Graph).Prepend(context.Project.Graph);
        foreach (GraphNode node in graphs.SelectMany(x => x.Nodes))
        {
            if (!context.Registry.TryGet(node.Type, out ICommandDefinition definition))
                continue;
            foreach (ParameterDefinition parameter in definition.Parameters.Where(x => x.Kind == ParameterKind.Module))
            {
                if (node.Parameters.TryGetValue(parameter.Name, out JsonNode? value)
                    && value is JsonValue jsonValue
                    && jsonValue.TryGetValue(out string? text)
                    && string.Equals(text, _actualOldName, StringComparison.OrdinalIgnoreCase))
                {
                    _updated.Add((node, parameter.Name, value));
                    node.Parameters[parameter.Name] = newName;
                }
            }
        }
    }

    public override void Revert(GraphEditContext context)
    {
        ModuleModel module = GetModule(context, newName);
        context.Project.Modules.Remove(newName);
        module.Name = _actualOldName;
        context.Project.Modules[_actualOldName] = module;
        foreach ((GraphNode node, string parameter, JsonNode? old) in _updated)
            node.Parameters[parameter] = old;
    }
}
