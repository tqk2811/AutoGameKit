namespace AutoGameKit.Graph.Commands.Enums;

/// <summary>Structural role of a command in its graph.</summary>
public enum CommandRole
{
    /// <summary>Ordinary command: runs, then follows one of its branches.</summary>
    Normal,

    /// <summary>Where the graph starts. Each graph has exactly one.</summary>
    Entry,

    /// <summary>Ends the graph (returns a result). A loop that reaches one has an exit.</summary>
    Terminal,
}
