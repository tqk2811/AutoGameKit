using AutoGameKit.Agent.Enums;
using AutoGameKit.Agent.Models;
using AutoGameKit.Device.Enums;

namespace AutoGameKit.Agent.Actions;

/// <summary>
/// Last check before actions reach a device: used on advisor answers (before they are saved) and on stored
/// patterns (before they are replayed, since a store can be edited or shared). Drops what is unusable or unsafe,
/// bounds the rest by <see cref="AgentActionLimits"/>. Stateless after construction, thread-safe.
/// <list type="bullet">
/// <item>Coordinates must be finite; they are clamped to 0..1.</item>
/// <item><c>Key</c> must name a <see cref="DeviceKey"/> (case-insensitive, stored with its canonical name); <see cref="DeviceKey.Power"/> is refused.</item>
/// <item><c>Text</c> longer than <see cref="AgentActionLimits.MaxTextLength"/> is dropped.</item>
/// <item><c>JumpToNode</c> must target one of the available nodes; with no node list every jump is dropped.</item>
/// <item>Waits share <see cref="AgentActionLimits.MaxTotalWait"/>; at most <see cref="AgentActionLimits.MaxActions"/> actions are kept.</item>
/// </list>
/// </summary>
public sealed class AgentActionSanitizer
{
    /// <summary>Keys an advisor may press: every <see cref="DeviceKey"/> except <see cref="DeviceKey.Power"/> (would lock the device).</summary>
    public static readonly IReadOnlySet<string> AllowedKeys = Enum.GetValues<DeviceKey>()
        .Where(x => x != DeviceKey.Power)
        .Select(x => x.ToString())
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sanitizer with the default <see cref="AgentActionLimits"/>.</summary>
    public static AgentActionSanitizer Default { get; } = new();

    private readonly AgentActionLimits _limits;

    public AgentActionSanitizer(AgentActionLimits? limits = null)
    {
        _limits = limits ?? new AgentActionLimits();
        if (_limits.MaxActions < 0 || _limits.MaxTextLength < 0 || _limits.MaxExplanationLength < 0 || _limits.MaxTotalWait < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(limits), "Action limits cannot be negative.");
    }

    public AgentActionLimits Limits => _limits;

    /// <param name="availableNodes">Nodes a <c>JumpToNode</c> may target; null or empty = no jump allowed.</param>
    public IReadOnlyList<AgentAction> Sanitize(IEnumerable<AgentAction> actions, IReadOnlyCollection<string>? availableNodes)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var result = new List<AgentAction>();
        int waitLeftMs = (int)Math.Min(int.MaxValue, _limits.MaxTotalWait.TotalMilliseconds);
        foreach (AgentAction action in actions)
        {
            if (result.Count >= _limits.MaxActions)
                break;

            AgentAction? clean = SanitizeOne(action, availableNodes, ref waitLeftMs);
            if (clean is not null)
                result.Add(clean);
        }

        return result;
    }

    /// <summary>Cuts an explanation to <see cref="AgentActionLimits.MaxExplanationLength"/>.</summary>
    public string? TrimExplanation(string? explanation)
        => explanation is null || explanation.Length <= _limits.MaxExplanationLength
            ? explanation
            : explanation[.._limits.MaxExplanationLength];

    private AgentAction? SanitizeOne(AgentAction? action, IReadOnlyCollection<string>? availableNodes, ref int waitLeftMs)
    {
        if (action is null || !Enum.IsDefined(action.Kind))
            return null;

        switch (action.Kind)
        {
            case AgentActionKind.Tap:
                return Point(action.X) is double x && Point(action.Y) is double y
                    ? new AgentAction { Kind = action.Kind, X = x, Y = y }
                    : null;

            case AgentActionKind.Swipe:
                if (Point(action.X) is not double sx || Point(action.Y) is not double sy || Point(action.X2) is not double ex || Point(action.Y2) is not double ey)
                    return null;
                int maxSwipe = (int)Math.Min(int.MaxValue, _limits.MaxSwipeDuration.TotalMilliseconds);
                return new AgentAction { Kind = action.Kind, X = sx, Y = sy, X2 = ex, Y2 = ey, DurationMs = action.DurationMs is int d ? Math.Clamp(d, 0, maxSwipe) : null };

            case AgentActionKind.Key:
                if (action.Key is null || !AllowedKeys.Contains(action.Key.Trim()))
                    return null;
                return new AgentAction { Kind = action.Kind, Key = Enum.Parse<DeviceKey>(action.Key.Trim(), ignoreCase: true).ToString() };

            case AgentActionKind.Text:
                return action.Text is { Length: > 0 } text && text.Length <= _limits.MaxTextLength
                    ? new AgentAction { Kind = action.Kind, Text = text }
                    : null;

            case AgentActionKind.Wait:
                if (action.DurationMs is not int wait || wait <= 0 || waitLeftMs <= 0)
                    return null;
                int granted = Math.Min(wait, waitLeftMs);
                waitLeftMs -= granted;
                return new AgentAction { Kind = action.Kind, DurationMs = granted };

            case AgentActionKind.JumpToNode:
                return action.NodeId is { Length: > 0 } node && availableNodes is not null && availableNodes.Contains(node)
                    ? new AgentAction { Kind = action.Kind, NodeId = node }
                    : null;

            default:
                // Back, Home: no argument.
                return new AgentAction { Kind = action.Kind };
        }
    }

    private static double? Point(double? value)
        => value is double v && double.IsFinite(v) ? Math.Clamp(v, 0, 1) : null;
}
