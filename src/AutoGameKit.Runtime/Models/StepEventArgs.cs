namespace AutoGameKit.Runtime.Models;

/// <summary>
/// A step that starts (<see cref="Record"/> null) or has ended. The Editor highlights
/// <see cref="Module"/>/<see cref="NodeId"/> of <see cref="Session"/>.
/// </summary>
public sealed class StepEventArgs : EventArgs
{
    public StepEventArgs(RunSession session, string? module, string nodeId, string nodeType, StepRecord? record)
    {
        Session = session;
        Module = module;
        NodeId = nodeId;
        NodeType = nodeType;
        Record = record;
    }

    public RunSession Session { get; }

    public string? Module { get; }

    public string NodeId { get; }

    public string NodeType { get; }

    public StepRecord? Record { get; }
}
