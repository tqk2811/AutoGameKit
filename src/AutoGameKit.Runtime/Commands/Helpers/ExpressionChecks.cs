using AutoGameKit.Graph.Validation.Enums;
using AutoGameKit.Graph.Validation.Models;
using AutoGameKit.Runtime.Expressions;

namespace AutoGameKit.Runtime.Commands.Helpers;

/// <summary>Edit-time checks shared by commands with expression parameters, so a typo is caught before running.</summary>
public static class ExpressionChecks
{
    /// <summary>An issue when parameter <paramref name="parameter"/> holds an expression that does not parse.</summary>
    public static IEnumerable<GraphIssue> Validate(NodeValidationContext context, string parameter)
    {
        if (context.Node.GetString(parameter) is not { Length: > 0 } source)
            return [];
        return Check(context, parameter, () => CompiledExpression.Parse(source));
    }

    /// <summary>An issue when a <c>${...}</c> of a text parameter does not parse.</summary>
    public static IEnumerable<GraphIssue> ValidateText(NodeValidationContext context, string parameter)
    {
        if (context.Node.GetString(parameter) is not { Length: > 0 } text)
            return [];
        return Check(context, parameter, () =>
        {
            foreach (string placeholder in ExpressionEvaluator.GetPlaceholders(text))
                CompiledExpression.Parse(placeholder);
        });
    }

    private static IEnumerable<GraphIssue> Check(NodeValidationContext context, string parameter, Action parse)
    {
        try
        {
            parse();
            return [];
        }
        catch (ExpressionException ex)
        {
            return [context.CreateIssue(IssueCode.InvalidParameterValue, ex.Message, parameter)];
        }
    }
}
