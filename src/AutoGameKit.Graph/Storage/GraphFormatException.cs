namespace AutoGameKit.Graph.Storage;

/// <summary>A project or module file cannot be read: bad JSON, unsupported schema version, wrong name.</summary>
public sealed class GraphFormatException : Exception
{
    public GraphFormatException(string message, string? filePath = null, Exception? innerException = null)
        : base(filePath is null ? message : $"{filePath}: {message}", innerException)
    {
        FilePath = filePath;
    }

    public string? FilePath { get; }
}
