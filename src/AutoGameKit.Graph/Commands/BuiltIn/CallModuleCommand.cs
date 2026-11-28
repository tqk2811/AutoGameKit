using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Commands.BuiltIn;

/// <summary>
/// Runs a module. Its branches are the outputs of the called module plus the implicit
/// <see cref="BranchIds.Stuck"/>. These are the nodes of the project graph, and can also call a
/// module from inside another module ("Gọi module khác").
/// </summary>
public sealed class CallModuleCommand : CommandDefinition
{
    public const string Id = "flow.callModule";
    public const string ModuleParameter = "module";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        new ParameterDefinition
        {
            Name = ModuleParameter,
            DisplayName = "Module",
            Kind = ParameterKind.Module,
            Required = true,
        },
    ];

    private static readonly BranchDefinition _stuck = new()
    {
        Id = BranchIds.Stuck,
        DisplayName = "Kẹt",
        UnconnectedMeansStuck = true,
    };

    public override string TypeId => Id;

    public override string DisplayName => "Gọi module";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    /// <summary>Module name set on the node, or null.</summary>
    public static string? GetModuleName(GraphNode node)
        => node.Parameters.TryGetValue(ModuleParameter, out JsonNode? value)
            && value is JsonValue jsonValue
            && jsonValue.TryGetValue(out string? name)
            ? name
            : null;

    public override IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project)
    {
        string? name = GetModuleName(node);
        if (name is null || !project.Modules.TryGetValue(name, out ModuleModel? module))
            return null;
        List<BranchDefinition> branches = module.Outputs
            .Select(x => new BranchDefinition { Id = x, DisplayName = x })
            .ToList();
        branches.Add(_stuck);
        return branches;
    }
}
