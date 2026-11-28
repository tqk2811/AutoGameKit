using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing.Models;

public sealed class GraphChangedEventArgs(EditRecord record, ValidationReport report) : EventArgs
{
    public EditRecord Record { get; } = record;

    /// <summary>Validation right after this change.</summary>
    public ValidationReport Report { get; } = report;

    public long Revision => Record.Revision;
}
