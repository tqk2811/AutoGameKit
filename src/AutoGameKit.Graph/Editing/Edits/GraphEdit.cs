using AutoGameKit.Graph.Editing.Interfaces;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Edits;

/// <summary>Base of the built-in edits: lookups that throw <see cref="GraphEditException"/>.</summary>
public abstract class GraphEdit : IGraphEdit
{
    public abstract string Description { get; }

    public abstract void Apply(GraphEditContext context);

    public abstract void Revert(GraphEditContext context);

    public override string ToString() => Description;

    /// <summary>"project" or "module 'X'", for descriptions.</summary>
    protected static string DescribeScope(string? module) => module is null ? "project" : $"module '{module}'";

    protected static GraphModel GetGraph(GraphEditContext context, string? module)
    {
        if (module is null)
            return context.Project.Graph;
        return context.Project.Modules.TryGetValue(module, out ModuleModel? found)
            ? found.Graph
            : throw new GraphEditException($"Module '{module}' does not exist.");
    }

    protected static ModuleModel GetModule(GraphEditContext context, string name)
        => context.Project.Modules.TryGetValue(name, out ModuleModel? module)
            ? module
            : throw new GraphEditException($"Module '{name}' does not exist.");

    protected static GraphNode GetNode(GraphModel graph, string nodeId, string? module)
        => graph.FindNode(nodeId) ?? throw new GraphEditException($"Node '{nodeId}' does not exist in {DescribeScope(module)}.");

    protected static List<VariableDefinition> GetVariables(GraphEditContext context, string? module)
        => module is null ? context.Project.Variables : GetModule(context, module).Variables;
}
