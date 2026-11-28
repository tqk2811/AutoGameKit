using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>Outcome of <c>GraphDocument.Execute</c>, <c>Undo</c> or <c>Redo</c>.</summary>
public sealed record EditResult
{
    public required bool Applied { get; init; }

    /// <summary>History line of the change; null when nothing was applied.</summary>
    public EditRecord? Record { get; init; }

    /// <summary>Why the edit could not be applied (bad target, nothing to undo...).</summary>
    public string? Error { get; init; }

    /// <summary>Blocking issues the edit would have introduced; the edit was rolled back.</summary>
    public IReadOnlyList<GraphIssue> RejectedBy { get; init; } = [];

    /// <summary>Validation of the document after the call (unchanged when nothing was applied).</summary>
    public required ValidationReport Report { get; init; }
}
