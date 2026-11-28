using System.Collections.Immutable;
using System.Text.Json;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Interfaces;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Helpers;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>
/// Renames a module and updates every parameter of kind <see cref="ParameterKind.Module"/> that
/// names it, in the project graph and in all modules. Which parameters reference a module is only
/// known from the command definition: for a node whose type is not registered (plugin missing) a
/// string parameter equal to the old name may be a reference, so it is left unchanged and reported
/// as a warning.
/// </summary>
public sealed class RenameModuleEdit(string oldName, string newName) : GraphEdit
{
    public override string Description => $"Rename module '{oldName}' to '{newName}'";

    public override ProjectModel Apply(ProjectModel project, GraphEditContext context)
    {
        ModuleModel module = GetModule(project, oldName);
        string actualOldName = module.Name;
        if (!ModuleNames.IsValid(newName))
            throw new GraphEditException($"'{newName}' cannot be used as a module name (it is also a file name).");
        bool caseOnly = string.Equals(actualOldName, newName, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && project.Modules.ContainsKey(newName))
            throw new GraphEditException($"Module '{newName}' already exists.");

        project = project with { Modules = project.Modules.Remove(actualOldName) };
        project = project.WithModule(module with { Name = newName });

        project = project with { Graph = UpdateReferences(project.Graph, null, actualOldName, context) };
        foreach (ModuleModel item in project.Modules.Values.ToList())
        {
            GraphModel graph = UpdateReferences(item.Graph, item.Name, actualOldName, context);
            if (!ReferenceEquals(graph, item.Graph))
                project = project.WithModule(item with { Graph = graph });
        }
        return project;
    }

    private GraphModel UpdateReferences(GraphModel graph, string? scope, string actualOldName, GraphEditContext context)
    {
        ImmutableArray<GraphNode>.Builder? nodes = null;
        for (int i = 0; i < graph.Nodes.Length; i++)
        {
            GraphNode node = graph.Nodes[i];
            if (!context.Registry.TryGet(node.Type, out ICommandDefinition definition))
            {
                if (node.Parameters.Values.Any(x => IsName(x, actualOldName)))
                {
                    context.AddWarning($"Node '{node.Id}' in {DescribeScope(scope)} has the unregistered type '{node.Type}' " +
                        $"and a parameter equal to '{actualOldName}'; it was not updated. Check it after installing the plugin.");
                }
                continue;
            }

            GraphNode updated = node;
            foreach (ParameterDefinition parameter in definition.Parameters.Where(x => x.Kind == ParameterKind.Module))
            {
                if (node.Parameters.TryGetValue(parameter.Name, out JsonElement value) && IsName(value, actualOldName))
                    updated = updated with { Parameters = updated.Parameters.SetItem(parameter.Name, JsonValues.From(newName)) };
            }
            if (!ReferenceEquals(updated, node))
            {
                nodes ??= graph.Nodes.ToBuilder();
                nodes[i] = updated;
            }
        }
        return nodes is null ? graph : graph with { Nodes = nodes.ToImmutable() };
    }

    private static bool IsName(JsonElement value, string name)
        => value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), name, StringComparison.OrdinalIgnoreCase);
}
