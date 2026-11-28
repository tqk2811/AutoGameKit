namespace AutoGameKit.Graph.Editing.Enums;

/// <summary>Who made a change.</summary>
public enum AuthorKind
{
    /// <summary>A person in the Editor.</summary>
    Human,

    /// <summary>An AI agent through MCP.</summary>
    Agent,

    /// <summary>The tool itself (migration, import, automatic fix).</summary>
    System,
}
