using System.Text.Json.Nodes;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Commands.BuiltIn;

/// <summary>
/// Ends the graph with a result. Inside a module the result must be one of the module outputs; in
/// the project graph it ends the whole run ("Kết thúc").
/// </summary>
public sealed class ReturnCommand : CommandDefinition
{
    public const string Id = "flow.return";
    public const string ResultParameter = "result";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        new ParameterDefinition
        {
            Name = ResultParameter,
            DisplayName = "Kết quả",
            Kind = ParameterKind.String,
            Required = true,
        },
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Trả về kết quả";

    public override string Group => CommandGroups.Control;

    public override GraphLevel Levels => GraphLevel.Both;

    public override CommandRole Role => CommandRole.Terminal;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context)
    {
        if (context.Module is null
            || !context.Node.Parameters.TryGetValue(ResultParameter, out JsonNode? value)
            || value is not JsonValue jsonValue
            || !jsonValue.TryGetValue(out string? result))
        {
            yield break;
        }
        if (!context.Module.Outputs.Contains(result, StringComparer.Ordinal))
        {
            yield return context.CreateIssue(IssueCode.ReturnResultNotDeclared,
                $"Result '{result}' is not an output of module '{context.Module.Name}'.", ResultParameter);
        }
    }
}
