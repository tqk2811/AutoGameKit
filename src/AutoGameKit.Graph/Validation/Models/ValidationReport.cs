using System.Collections.Immutable;
using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Models;

/// <summary>Result of validating a whole project.</summary>
public sealed class ValidationReport
{
    public ValidationReport(IReadOnlyList<GraphIssue> issues)
    {
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
        Interfaces = [];
        ModuleScopes = ImmutableDictionary<string, ScopeValidation>.Empty;
    }

    internal ValidationReport(IReadOnlyList<GraphIssue> issues, GraphValidator validator, ImmutableArray<ModuleInterface> interfaces,
        ScopeValidation projectScope, ImmutableDictionary<string, ScopeValidation> moduleScopes)
    {
        Issues = issues;
        Validator = validator;
        Interfaces = interfaces;
        ProjectScope = projectScope;
        ModuleScopes = moduleScopes;
    }

    public static ValidationReport Empty { get; } = new([]);

    public IReadOnlyList<GraphIssue> Issues { get; }

    // Inputs and results per scope, for GraphValidator to reuse; see its remarks.
    internal GraphValidator? Validator { get; }

    internal ImmutableArray<ModuleInterface> Interfaces { get; }

    internal ScopeValidation? ProjectScope { get; }

    internal ImmutableDictionary<string, ScopeValidation> ModuleScopes { get; }

    public IEnumerable<GraphIssue> Errors => Issues.Where(x => x.Severity == IssueSeverity.Error);

    public IEnumerable<GraphIssue> Warnings => Issues.Where(x => x.Severity == IssueSeverity.Warning);

    public bool HasErrors => Issues.Any(x => x.Severity == IssueSeverity.Error);

    /// <summary>True when Runtime must refuse to run the project (structural problems, see <c>IssueInfo.Blocking</c>).</summary>
    public bool HasBlocking => Issues.Any(x => x.IsBlocking);

    /// <summary>Issues of one module, or of the project graph when <paramref name="module"/> is null.</summary>
    public IEnumerable<GraphIssue> For(string? module)
        => Issues.Where(x => string.Equals(x.Module, module, StringComparison.OrdinalIgnoreCase));
}
