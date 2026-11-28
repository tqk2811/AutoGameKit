namespace AutoGameKit.Graph.Editing.Models;

/// <summary>A handler of <c>GraphDocument.Changed</c> threw; the change itself was committed.</summary>
public sealed class HandlerFailedEventArgs(Exception exception, GraphChangedEventArgs change) : EventArgs
{
    public Exception Exception { get; } = exception;

    /// <summary>The notification the handler failed on.</summary>
    public GraphChangedEventArgs Change { get; } = change;
}
