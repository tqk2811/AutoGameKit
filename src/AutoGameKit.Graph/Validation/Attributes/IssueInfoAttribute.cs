using AutoGameKit.Graph.Validation.Enums;

namespace AutoGameKit.Graph.Validation.Attributes;

/// <summary>Default severity of an <see cref="IssueCode"/> and whether an edit may introduce it.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class IssueInfoAttribute(IssueSeverity severity, bool blocking = false) : Attribute
{
    public IssueSeverity Severity { get; } = severity;

    /// <summary>
    /// True for structural problems an edit is never allowed to introduce (the document rejects the
    /// edit). Non-blocking issues are the normal state of a graph being drawn (branch not connected
    /// yet, required parameter not filled yet) and are only reported.
    /// </summary>
    public bool Blocking { get; } = blocking;
}
