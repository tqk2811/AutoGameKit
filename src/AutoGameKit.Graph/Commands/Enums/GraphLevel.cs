namespace AutoGameKit.Graph.Commands.Enums;

/// <summary>Graphs a command may be placed in.</summary>
[Flags]
public enum GraphLevel
{
    /// <summary>The project graph (level 1: module calls).</summary>
    Project = 1,

    /// <summary>The graph inside a module (level 2: commands).</summary>
    Module = 2,

    Both = Project | Module,
}
