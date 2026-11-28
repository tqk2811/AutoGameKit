namespace AutoGameKit.Agent.Enums;

/// <summary>One step of a recovery sequence, independent of the device type (Runtime maps it to <c>IDevice</c> calls or a graph jump).</summary>
public enum AgentActionKind
{
    /// <summary>Tap at (<c>X</c>, <c>Y</c>).</summary>
    Tap,

    /// <summary>Swipe from (<c>X</c>, <c>Y</c>) to (<c>X2</c>, <c>Y2</c>) in <c>DurationMs</c>.</summary>
    Swipe,

    /// <summary>Press the named <c>Key</c>.</summary>
    Key,

    /// <summary>Type <c>Text</c>.</summary>
    Text,

    /// <summary>Wait <c>DurationMs</c>.</summary>
    Wait,

    /// <summary>Android back / Escape.</summary>
    Back,

    /// <summary>Android home.</summary>
    Home,

    /// <summary>Continue the graph at <c>NodeId</c>.</summary>
    JumpToNode,
}
