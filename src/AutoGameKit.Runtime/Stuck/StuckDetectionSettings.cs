using System.Text.Json;
using AutoGameKit.Graph.Models;

namespace AutoGameKit.Runtime.Stuck;

/// <summary>
/// Per-project, per-module and per-node overrides of the stuck detection limits, read from the project setting
/// <c>stuckDetection</c> on top of <see cref="RunOptions"/>:
/// <code>
/// "stuckDetection": {
///   "maxCycleRepeats": 30, "noProgressTimeoutMs": 600000,
///   "modules": { "Farm": { "maxCycleRepeats": 0 } },
///   "nodes": { "Farm/battle": { "noProgressTimeoutMs": 1800000 }, "/start": { ... } }
/// }
/// </code>
/// A node key is <c>module/node</c>, with an empty module for the project graph. The most specific level wins.
/// <c>maxCycleRepeats</c> 0 turns the cycle detection off for the node (running it restarts the cycle counting, so
/// one such node in a loop is enough to allow the loop); <c>noProgressTimeoutMs</c> 0 or null turns the no-progress
/// check off. Unknown or invalid values are ignored. Immutable once read.
/// </summary>
internal sealed class StuckDetectionSettings
{
    public const string SettingName = "stuckDetection";

    private readonly Limits _project;
    private readonly Dictionary<string, Override> _modules;
    private readonly Dictionary<string, Override> _nodes;

    private StuckDetectionSettings(Limits project, Dictionary<string, Override> modules, Dictionary<string, Override> nodes)
    {
        _project = project;
        _modules = modules;
        _nodes = nodes;
    }

    public static StuckDetectionSettings Read(ProjectModel project, RunOptions options)
    {
        Limits limits = new(options.MaxCycleRepeats, options.NoProgressTimeout);
        Dictionary<string, Override> modules = new(StringComparer.Ordinal);
        Dictionary<string, Override> nodes = new(StringComparer.Ordinal);
        if (project.Settings.TryGetValue(SettingName, out JsonElement setting) && setting.ValueKind == JsonValueKind.Object)
        {
            limits = ReadOverride(setting).Apply(limits);
            ReadMap(setting, "modules", modules);
            ReadMap(setting, "nodes", nodes);
        }
        return new StuckDetectionSettings(limits, modules, nodes);
    }

    /// <summary>Limits that apply to <paramref name="nodeId"/> of <paramref name="module"/> (null = project graph).</summary>
    public Limits For(string? module, string nodeId)
    {
        Limits limits = _project;
        if (module is not null && _modules.TryGetValue(module, out Override? byModule))
            limits = byModule.Apply(limits);
        if (_nodes.TryGetValue((module ?? "") + "/" + nodeId, out Override? byNode))
            limits = byNode.Apply(limits);
        return limits;
    }

    private static void ReadMap(JsonElement setting, string name, Dictionary<string, Override> target)
    {
        if (!setting.TryGetProperty(name, out JsonElement map) || map.ValueKind != JsonValueKind.Object)
            return;
        foreach (JsonProperty entry in map.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.Object)
                target[entry.Name] = ReadOverride(entry.Value);
        }
    }

    private static Override ReadOverride(JsonElement value)
    {
        int? repeats = value.TryGetProperty("maxCycleRepeats", out JsonElement r) && r.ValueKind == JsonValueKind.Number
            && r.TryGetInt32(out int count) && count >= 0
                ? count
                : null;
        bool hasTimeout = false;
        TimeSpan? timeout = null;
        if (value.TryGetProperty("noProgressTimeoutMs", out JsonElement t))
        {
            if (t.ValueKind == JsonValueKind.Null)
            {
                hasTimeout = true;
            }
            else if (t.ValueKind == JsonValueKind.Number && t.TryGetDouble(out double ms) && ms >= 0 && double.IsFinite(ms))
            {
                hasTimeout = true;
                timeout = ms == 0 ? null : TimeSpan.FromMilliseconds(ms);
            }
        }
        return new Override(repeats, hasTimeout, timeout);
    }

    /// <summary>Effective limits of a node. <see cref="MaxCycleRepeats"/> 0 = cycle detection off; null timeout = no-progress check off.</summary>
    public readonly record struct Limits(int MaxCycleRepeats, TimeSpan? NoProgressTimeout);

    private sealed record Override(int? MaxCycleRepeats, bool HasTimeout, TimeSpan? NoProgressTimeout)
    {
        public Limits Apply(Limits limits) => new(MaxCycleRepeats ?? limits.MaxCycleRepeats, HasTimeout ? NoProgressTimeout : limits.NoProgressTimeout);
    }
}
