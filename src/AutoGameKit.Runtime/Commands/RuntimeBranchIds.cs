namespace AutoGameKit.Runtime.Commands;

/// <summary>Branch ids of built-in Runtime commands that <see cref="Graph.Commands.BranchIds"/> does not have.</summary>
public static class RuntimeBranchIds
{
    /// <summary>A counted loop runs its body again.</summary>
    public const string Loop = "loop";

    /// <summary>A counted loop is over.</summary>
    public const string Done = "done";
}
