using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Attributes;

/// <summary>Default severity of an <see cref="IssueCode"/> and whether it blocks running the project.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class IssueInfoAttribute(IssueSeverity severity, bool blocking = false) : Attribute
{
    public IssueSeverity Severity { get; } = severity;

    /// <summary>
    /// True for structural problems Runtime cannot run with (dangling edge, wrong parameter type...):
    /// edits introducing them are still committed so the author can fix them step by step, but
    /// Runtime refuses to run while <c>ValidationReport.HasBlocking</c>. Non-blocking issues are the
    /// normal state of a graph being drawn (branch not connected yet) and are only reported.
    /// </summary>
    public bool Blocking { get; } = blocking;
}
