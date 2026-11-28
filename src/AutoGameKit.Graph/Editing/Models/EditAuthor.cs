using AutoGameKit.Graph.Editing.Enums;

namespace AutoGameKit.Graph.Editing.Models;

/// <summary>Author of a change: a person, or an agent identified by its MCP client name.</summary>
public sealed record EditAuthor
{
    public required AuthorKind Kind { get; init; }

    public required string Name { get; init; }

    public static EditAuthor Human(string name) => new() { Kind = AuthorKind.Human, Name = name };

    public static EditAuthor Agent(string name) => new() { Kind = AuthorKind.Agent, Name = name };

    public static EditAuthor System { get; } = new() { Kind = AuthorKind.System, Name = "system" };

    public override string ToString() => $"{Kind}:{Name}";
}
