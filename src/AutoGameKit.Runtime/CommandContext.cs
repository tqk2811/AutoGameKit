using System.Drawing;
using System.Globalization;
using System.Text.Json;
using AutoGameKit.Core.Models;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Graph.Compilation;
using AutoGameKit.Runtime.Expressions;
using AutoGameKit.Runtime.Helpers;
using AutoGameKit.Runtime.Interfaces;
using AutoGameKit.Vision;
using AutoGameKit.Vision.Models;
using Microsoft.Extensions.Logging;

namespace AutoGameKit.Runtime;

/// <summary>
/// What an <see cref="ICommandExecutor"/> gets for one step: the device, the variables, the node and its
/// parameters (definition defaults applied), the cached screen, the shared services, and the step token.
/// <para>
/// Named <c>CommandContext</c> rather than <c>ExecutionContext</c> so it does not clash with
/// <see cref="System.Threading.ExecutionContext"/>, which every file imports implicitly.
/// Valid only during the step; used from the session thread only.
/// </para>
/// </summary>
public sealed class CommandContext
{
    private readonly RunSession _session;
    private readonly ScreenCache _screen;
    private readonly IDictionary<string, object?> _nodeState;

    internal CommandContext(RunSession session, ScreenCache screen, CompiledNode node, string? module, VariableScope variables,
        IDictionary<string, object?> nodeState, ILogger logger, CancellationToken cancellationToken)
    {
        _session = session;
        _screen = screen;
        _nodeState = nodeState;
        Node = node;
        Module = module;
        Variables = variables;
        Logger = logger;
        CancellationToken = cancellationToken;
    }

    public RunSession Session => _session;

    public IDevice Device => _session.Device;

    /// <summary>The device as Android, or null for other platforms.</summary>
    public IAndroidDevice? Android => _session.Device as IAndroidDevice;

    public CompiledNode Node { get; }

    /// <summary>Module of the node; null for the project graph.</summary>
    public string? Module { get; }

    /// <summary>Variables visible at the node (module locals over session globals).</summary>
    public VariableScope Variables { get; }

    public ILogger Logger { get; }

    /// <summary>Cancelled when the session stops, the device is lost, or the step timeout passes.</summary>
    public CancellationToken CancellationToken { get; }

    public VisionServices Vision => _session.Services.Vision;

    public ExpressionEvaluator Expressions => _session.Services.Expressions;

    public TimeProvider Time => _session.Services.TimeProvider;

    public IAiAdvisor AiAdvisor => _session.Services.AiAdvisor;

    /// <summary>Hourly AI quota of this device.</summary>
    public IAiCallBudget AiBudget => _session.AiBudget;

    /// <summary>Screens known by name (project setting <c>screens</c> plus <see cref="VisionServices.Screens"/>).</summary>
    public IReadOnlyDictionary<string, ScreenDefinition> Screens => _session.Screens;

    /// <summary>The current screen, captured when none is cached or <paramref name="refresh"/> is set. Do not dispose or keep it.</summary>
    public Task<SearchImage> GetScreenAsync(bool refresh = false) => _screen.GetImageAsync(refresh, CancellationToken);

    /// <summary>The frame of the current screen (same caching). Do not dispose or keep it; clone to keep.</summary>
    public Task<Frame> GetFrameAsync(bool refresh = false) => _screen.GetFrameAsync(refresh, CancellationToken);

    /// <summary>Forgets the cached screen; call after acting on the device so later commands see the new screen.</summary>
    public void InvalidateScreen() => _screen.Invalidate();

    /// <summary>
    /// Tells the stuck detection that this run moved the script forward, even if the screen did not change: the node
    /// cycle counting, the no-progress timer and the stuck attempts of every node start afresh (same as a module return).
    /// Call it only for REAL progress, e.g. a counted loop advancing to its next iteration (<c>control.loop</c>) or a
    /// command that reached a new state of the game; calling it on every run of a command that may loop forever hides
    /// that loop from the stuck detection.
    /// </summary>
    public void ReportProgress() => _session.ReportProgress();

    /// <summary>State kept per node while its graph is running (reset when the module is called again).</summary>
    public object? GetNodeState() => _nodeState.TryGetValue(Node.Id, out object? value) ? value : null;

    public void SetNodeState(object? value) => _nodeState[Node.Id] = value;

    /// <summary>
    /// Waits on purpose (<c>control.wait</c>, the polling of the wait commands). The time waited does not count as
    /// time without progress for the stuck detection; use it rather than <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>.
    /// </summary>
    public async Task DelayAsync(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
            return;
        long start = Time.GetTimestamp();
        try
        {
            await Task.Delay(delay, Time, CancellationToken);
        }
        finally
        {
            _session.ExcludeWait(Time.GetElapsedTime(start));
        }
    }

    /// <summary>
    /// Maps a point picked on the project's design resolution (project setting <c>resolution</c>,
    /// <c>{"width", "height"}</c>) to the device screen; unchanged when the project has no such setting.
    /// </summary>
    public async Task<Point> ScaleToScreenAsync(Point point)
    {
        if (_session.DesignResolution is not Size design)
            return point;
        Size screen = await Device.GetScreenSizeAsync(CancellationToken);
        if (screen == design || screen.Width <= 0 || screen.Height <= 0)
            return point;
        return new Point((int)Math.Round(point.X * (double)screen.Width / design.Width), (int)Math.Round(point.Y * (double)screen.Height / design.Height));
    }

    public bool HasParameter(string name) => Node.Parameters.ContainsKey(name);

    public string? GetString(string name)
        => Node.Parameters.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public string GetRequiredString(string name)
        => GetString(name) is { Length: > 0 } text ? text : throw MissingParameter(name);

    public long GetInteger(string name, long fallback)
        => Node.Parameters.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)
            ? number
            : fallback;

    public double GetNumber(string name, double fallback)
        => Node.Parameters.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : fallback;

    public bool GetBoolean(string name, bool fallback)
        => Node.Parameters.TryGetValue(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    /// <summary>A duration parameter (milliseconds).</summary>
    public TimeSpan GetDuration(string name, TimeSpan fallback)
        => Node.Parameters.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            ? TimeSpan.FromMilliseconds(value.GetDouble())
            : fallback;

    public Point? GetPoint(string name) => GetValue(name) as Point?;

    public Point GetRequiredPoint(string name) => GetPoint(name) ?? throw MissingParameter(name);

    public Rectangle? GetRegion(string name) => GetValue(name) as Rectangle?;

    /// <summary>A parameter as a variable value (see <see cref="RuntimeValues.FromJson"/>); null when absent.</summary>
    public object? GetValue(string name) => Node.Parameters.TryGetValue(name, out JsonElement value) ? RuntimeValues.FromJson(value) : null;

    /// <summary>A string parameter with every <c>${expression}</c> replaced (see <see cref="ExpressionEvaluator.Interpolate"/>).</summary>
    public string? GetText(string name) => GetString(name) is string text ? Expressions.Interpolate(text, Variables) : null;

    /// <summary>Evaluates a parameter of kind Expression.</summary>
    public object? Evaluate(string name) => Expressions.Evaluate(GetRequiredString(name), Variables);

    /// <summary>Stores <paramref name="value"/> in the variable named by parameter <paramref name="parameter"/>, when the node sets it.</summary>
    public void SetOutput(string parameter, object? value)
    {
        if (GetString(parameter) is { Length: > 0 } variable)
            Variables.Set(variable, value);
    }

    private InvalidOperationException MissingParameter(string name)
        => new(string.Format(CultureInfo.InvariantCulture, "Node '{0}' ({1}) is missing parameter '{2}'.", Node.Id, Node.Node.Type, name));
}
