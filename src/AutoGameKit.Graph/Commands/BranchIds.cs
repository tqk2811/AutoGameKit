namespace AutoGameKit.Graph.Commands;

/// <summary>
/// Well-known branch ids. Saved files store these ids; the Editor shows the display name declared by
/// the command. Plugins may declare other ids.
/// </summary>
public static class BranchIds
{
    /// <summary>The single way out of a command that cannot fail.</summary>
    public const string Next = "next";

    public const string Success = "success";

    public const string Failure = "failure";

    /// <summary>
    /// Implicit result of every module call: the module got stuck and stuck handling did not recover.
    /// Leaving it unconnected passes the stuck state up to the caller.
    /// </summary>
    public const string Stuck = "stuck";

    public const string Found = "found";

    public const string NotFound = "notFound";

    /// <summary>Leaving it unconnected is valid: Runtime treats a timeout without an edge as stuck.</summary>
    public const string Timeout = "timeout";

    public const string True = "true";

    public const string False = "false";
}
