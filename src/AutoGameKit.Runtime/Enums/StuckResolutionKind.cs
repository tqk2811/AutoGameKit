namespace AutoGameKit.Runtime.Enums;

public enum StuckResolutionKind
{
    /// <summary>The handler found nothing: follow the <c>stuck</c> branch of a calling module node, else end as stuck.</summary>
    Unresolved,

    /// <summary>Run <see cref="Models.StuckResolution.Actions"/>, then run the stuck node again.</summary>
    Retry,

    /// <summary>Run the actions, then continue at a node of the current graph, or call another module.</summary>
    JumpTo,

    /// <summary>Run the actions, then leave the current module returning <see cref="Models.StuckResolution.Result"/>.</summary>
    ExitModule,

    /// <summary>Stop the session.</summary>
    Stop,
}
