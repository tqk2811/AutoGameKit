using AutoGameKit.Graph.Commands;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>What an edit works on. Only valid while the document lock is held.</summary>
public sealed record GraphEditContext
{
    public required ProjectModel Project { get; init; }

    public required CommandRegistry Registry { get; init; }
}
