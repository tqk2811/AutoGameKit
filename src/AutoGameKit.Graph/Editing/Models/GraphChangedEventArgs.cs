using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing.Models;

public sealed class GraphChangedEventArgs(ProjectSnapshot snapshot, EditRecord? record) : EventArgs
{
    /// <summary>State right after this change.</summary>
    public ProjectSnapshot Snapshot { get; } = snapshot;

    /// <summary>History line of the do/undo/redo; null when only the validation changed (revalidation).</summary>
    public EditRecord? Record { get; } = record;

    public ValidationReport Report => Snapshot.Report;

    public long Revision => Snapshot.Revision;
}
