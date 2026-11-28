namespace AutoGameKit.Graph.Editing;

/// <summary>An edit cannot be applied to the current model (missing node, name taken...).</summary>
public sealed class GraphEditException(string message) : InvalidOperationException(message);
