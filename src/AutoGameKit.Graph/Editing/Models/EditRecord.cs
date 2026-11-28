using AutoGameKit.Graph.Editing.Enums;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>One line of the change history: who did, undid or redid which edit, and when.</summary>
public sealed record EditRecord
{
    /// <summary>Document revision after this change.</summary>
    public required long Revision { get; init; }

    public required EditAction Action { get; init; }

    public required string Description { get; init; }

    public required EditAuthor Author { get; init; }

    public required DateTimeOffset Timestamp { get; init; }
}
