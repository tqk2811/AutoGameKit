using AutoGameKit.Graph.Models;
using AutoGameKit.Graph.Validation.Models;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>
/// One immutable state of a <c>GraphDocument</c>: the project, its validation and the revision that
/// produced them. Safe to keep and read from any thread; Runtime runs from a snapshot and checks
/// <see cref="ValidationReport.HasBlocking"/> first.
/// </summary>
public sealed record ProjectSnapshot
{
    public required ProjectModel Project { get; init; }

    /// <summary>Validation of <see cref="Project"/>.</summary>
    public required ValidationReport Report { get; init; }

    /// <summary>Document revision of this state; 0 for the state the document was created with.</summary>
    public required long Revision { get; init; }
}
