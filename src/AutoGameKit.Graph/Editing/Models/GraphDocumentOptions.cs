namespace AutoGameKit.Graph.Editing.Models;

public sealed record GraphDocumentOptions
{
    public static GraphDocumentOptions Default { get; } = new();

    /// <summary>Undo steps kept; the oldest are dropped beyond it. Must be at least 1.</summary>
    public int MaxUndoCount { get; init; } = 500;

    /// <summary>History lines kept (<c>GraphDocument.History</c>); the oldest are dropped beyond it. Must be at least 1.</summary>
    public int MaxHistoryCount { get; init; } = 1000;

    /// <summary>
    /// A <c>MoveNodeEdit</c> by the same author on the same node within this time of the previous
    /// one replaces that undo step instead of adding one, so dragging a node does not flood the
    /// history. <see cref="TimeSpan.Zero"/> turns merging off.
    /// </summary>
    public TimeSpan MoveMergeWindow { get; init; } = TimeSpan.FromSeconds(1);
}
