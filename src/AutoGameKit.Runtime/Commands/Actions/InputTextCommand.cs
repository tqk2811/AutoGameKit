using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;

namespace AutoGameKit.Runtime.Commands.Actions;

/// <summary>Types text into the focused field; <c>${expression}</c> placeholders are replaced.</summary>
public sealed class InputTextCommand : ActionCommand
{
    public const string Id = "action.inputText";
    public const string TextParameter = "text";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
        [Parameter(TextParameter, "Chữ", ParameterKind.String, required: true, description: "Chèn biến bằng ${tên}")];

    public override string TypeId => Id;

    public override string DisplayName => "Nhập chữ";

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context) => ExpressionChecks.ValidateText(context, TextParameter);

    protected override async Task<string> ActAsync(CommandContext context)
    {
        await context.Device.InputTextAsync(context.GetText(TextParameter) ?? "", context.CancellationToken);
        return BranchIds.Next;
    }
}
