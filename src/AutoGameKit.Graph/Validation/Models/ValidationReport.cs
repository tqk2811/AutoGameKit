using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>Result of validating a whole project.</summary>
public sealed class ValidationReport
{
    public ValidationReport(IReadOnlyList<GraphIssue> issues)
    {
        Issues = issues;
    }

    public static ValidationReport Empty { get; } = new([]);

    public IReadOnlyList<GraphIssue> Issues { get; }

    public IEnumerable<GraphIssue> Errors => Issues.Where(x => x.Severity == IssueSeverity.Error);

    public IEnumerable<GraphIssue> Warnings => Issues.Where(x => x.Severity == IssueSeverity.Warning);

    public bool HasErrors => Issues.Any(x => x.Severity == IssueSeverity.Error);

    /// <summary>True when Runtime must refuse to run the project (structural problems, see <c>IssueInfo.Blocking</c>).</summary>
    public bool HasBlocking => Issues.Any(x => x.IsBlocking);

    /// <summary>Issues of one module, or of the project graph when <paramref name="module"/> is null.</summary>
    public IEnumerable<GraphIssue> For(string? module)
        => Issues.Where(x => string.Equals(x.Module, module, StringComparison.OrdinalIgnoreCase));
}
