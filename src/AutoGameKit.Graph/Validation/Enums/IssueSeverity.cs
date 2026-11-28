namespace AutoGameKit.Graph.Validation.Enums;

public enum IssueSeverity
{
    /// <summary>The graph runs, but probably not as intended.</summary>
    Warning,

    /// <summary>The graph cannot run until this is fixed.</summary>
    Error,
}
