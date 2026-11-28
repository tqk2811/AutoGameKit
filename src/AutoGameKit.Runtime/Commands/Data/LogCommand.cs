using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime.Commands.Data;

/// <summary>Writes a message (with <c>${expression}</c> placeholders) to the session logger. Branch: <c>next</c>.</summary>
public sealed class LogCommand : RuntimeCommand
{
    public const string Id = "data.log";
    public const string MessageParameter = "message";
    public const string LevelParameter = "level";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(MessageParameter, "Nội dung", ParameterKind.String, required: true, description: "Chèn biến bằng ${tên}"),
        Parameter(LevelParameter, "Mức", ParameterKind.Enum, fallback: "information", values: ["debug", "information", "warning", "error"]),
    ];

    public override string TypeId => Id;

    public override string DisplayName => "Ghi log";

    public override string Group => CommandGroups.Data;

    public override GraphLevel Levels => GraphLevel.Both;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    protected override IReadOnlyList<BranchDefinition> Branches => [NextBranch];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ExpressionChecks.ValidateText(context, MessageParameter);

    public override Task<string> ExecuteAsync(CommandContext context)
    {
        LogLevel level = context.GetString(LevelParameter) switch
        {
            "debug" => LogLevel.Debug,
            "warning" => LogLevel.Warning,
            "error" => LogLevel.Error,
            _ => LogLevel.Information,
        };
        context.Logger.Log(level, "[{Device}] {Message}", context.Session.DeviceKey, context.GetText(MessageParameter));
        return Task.FromResult(BranchIds.Next);
    }
}
