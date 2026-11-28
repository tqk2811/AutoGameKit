using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>Outcome of <c>GraphDocument.Execute</c>, <c>Undo</c> or <c>Redo</c>.</summary>
public sealed record EditResult
{
    public required bool Applied { get; init; }

    /// <summary>History line of the change; null when nothing was applied.</summary>
    public EditRecord? Record { get; init; }

    /// <summary>Why the edit could not be applied (bad target, name taken, nothing to undo...).</summary>
    public string? Error { get; init; }

    /// <summary>Things to check by hand, reported by the edit (it was applied).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Nodes added by the edit, with their final ids.</summary>
    public IReadOnlyList<NodeReference> AddedNodes { get; init; } = [];

    /// <summary>Issues of the new state that the previous state did not have.</summary>
    public IReadOnlyList<GraphIssue> IntroducedIssues { get; init; } = [];

    /// <summary>State of the document after the call (unchanged when nothing was applied).</summary>
    public required ProjectSnapshot Snapshot { get; init; }

    public ValidationReport Report => Snapshot.Report;
}
