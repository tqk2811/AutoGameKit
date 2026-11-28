using AutoGameKit.Core.Models;
using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Commands.Helpers;
using AutoGameKit.Runtime.Models;
using AutoGameKit.Runtime.Stuck;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime.Commands.Ai;

/// <summary>
/// Sends the screen and a question to <see cref="Interfaces.IAiAdvisor"/> and follows the branch named by the
/// answer. Branches: one per entry of <c>choices</c> (comma-separated), plus <c>failure</c> when the hourly AI
/// quota of the device is used up, no AI is configured, or the answer is not one of the choices.
/// <para>
/// A call takes one unit of the hourly quota only when a real advisor is configured; an advisor that throws or is
/// cancelled gives the unit back (and the error goes to the <c>failure</c> edge as a command error).
/// The advisor gets its own copy of the frame, disposed after the call.
/// </para>
/// </summary>
public sealed class AskAiCommand : RuntimeCommand
{
    public const string Id = "ai.ask";
    public const string QuestionParameter = "question";
    public const string ChoicesParameter = "choices";
    public const string VariableParameter = "variable";

    private static readonly IReadOnlyList<ParameterDefinition> _parameters =
    [
        Parameter(QuestionParameter, "Câu hỏi", ParameterKind.String, required: true, description: "Chèn biến bằng ${tên}"),
        Parameter(ChoicesParameter, "Các lựa chọn (nhánh)", ParameterKind.String, required: true, description: "Cách nhau bởi dấu phẩy, vd: yes,no"),
        Parameter(VariableParameter, "Lưu câu trả lời vào biến", ParameterKind.Variable),
    ];

    private static readonly BranchDefinition _failure = Branch(BranchIds.Failure, "Thất bại");

    public override string TypeId => Id;

    public override string DisplayName => "Hỏi AI";

    public override string Group => CommandGroups.Ai;

    public override IReadOnlyList<ParameterDefinition> Parameters => _parameters;

    public override IReadOnlyList<BranchDefinition>? GetBranches(GraphNode node, ProjectModel project)
        => [.. ParseChoices(node.GetString(ChoicesParameter)).Select(x => Branch(x, x)), _failure];

    public override IEnumerable<GraphIssue> Validate(NodeValidationContext context)
    {
        IReadOnlyList<string> choices = ParseChoices(context.Node.GetString(ChoicesParameter));
        if (choices.Contains(BranchIds.Failure, StringComparer.Ordinal) || choices.Contains(BranchIds.Stuck, StringComparer.Ordinal))
            yield return context.CreateIssue(IssueCode.InvalidParameterValue, "'failure' and 'stuck' cannot be choices.", ChoicesParameter);
        foreach (GraphIssue issue in ExpressionChecks.ValidateText(context, QuestionParameter))
            yield return issue;
    }

    public override async Task<string> ExecuteAsync(CommandContext context)
    {
        IReadOnlyList<string> choices = ParseChoices(context.GetString(ChoicesParameter));
        if (context.AiAdvisor is NullAiAdvisor)
        {
            context.Logger.LogWarning("No AI advisor is configured; '{Node}' takes failure.", context.Node.Id);
            return BranchIds.Failure;
        }
        string text = context.GetText(QuestionParameter) ?? "";
        // Capture before taking quota: a failing capture must not cost a call.
        using Frame frame = (await context.GetFrameAsync()).Clone();
        if (!context.AiBudget.TryAcquire(out AiCallTicket ticket))
        {
            context.Logger.LogWarning("Hourly AI quota of {Device} is used up; '{Node}' takes failure.", context.Session.DeviceKey, context.Node.Id);
            return BranchIds.Failure;
        }
        AiQuestion question = new()
        {
            DeviceKey = context.Session.DeviceKey,
            Module = context.Module,
            NodeId = context.Node.Id,
            Question = text,
            Choices = choices,
            Frame = frame,
            Variables = context.Variables.Snapshot(),
        };
        AiAdvice advice;
        try
        {
            advice = await context.AiAdvisor.AskAsync(question, context.CancellationToken) ?? AiAdvice.None;
        }
        catch
        {
            context.AiBudget.Refund(ticket);
            throw;
        }
        context.SetOutput(VariableParameter, advice.Answer);
        return advice.Choice is string choice && choices.Contains(choice, StringComparer.Ordinal) ? choice : BranchIds.Failure;
    }

    private static IReadOnlyList<string> ParseChoices(string? text)
        => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
}
