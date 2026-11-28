using System.ComponentModel;
using AutoGameKit.Device.Models;
using AutoGameKit.Editor.Services;
using AutoGameKit.Runtime;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace AutoGameKit.Editor.Mcp;

/// <summary>MCP tools for test runs (Plan 8.2 "Chạy thử"): same <see cref="RunController"/> as the Run button of the Editor.</summary>
[McpServerToolType]
public sealed class RunTools(RunController runs, McpRunPolicy policy, EditorSession session)
{
    [McpServerTool(Name = "list_devices", ReadOnly = true), Description("Android devices (adb) and Windows windows. start_run only accepts an allowed one (the device selected in the Editor, or one the user allowed in the settings).")]
    public async Task<string> ListDevices(CancellationToken cancellationToken)
    {
        IReadOnlyList<DeviceInfo> devices = await runs.ListDevicesAsync(cancellationToken);
        return GraphTools.Serialize(devices.Select(x => new { x.Key, x.Name, platform = x.Platform.ToString(), allowed = policy.IsAllowed(x.Key) }));
    }

    [McpServerTool(Name = "start_run"), Description("Runs the project (or one module) on a device from the current graph. Returns at once; follow it with get_run_status / get_run_log.")]
    public async Task<string> StartRun(
        [Description("Device key from list_devices.")] string deviceKey,
        [Description("Module to run alone; empty = the whole project.")] string? module = null,
        CancellationToken cancellationToken = default)
    {
        // Checked again by StartAsync under its lock: the settings or the Editor state can change while devices are listed.
        string? Deny() => policy.Deny(deviceKey)
            ?? (session.AgentEditsBlocked ? new EditorBusyException().Message : null);
        if (Deny() is { } denied)
            throw new McpException(denied);
        IReadOnlyList<DeviceInfo> devices = await runs.ListDevicesAsync(cancellationToken);
        DeviceInfo device = devices.FirstOrDefault(x => x.Key == deviceKey)
            ?? throw new McpException($"Device '{deviceKey}' not found (see list_devices).");
        try
        {
            await runs.StartAsync(device, string.IsNullOrWhiteSpace(module) ? null : module, cancellationToken, Deny);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            throw new McpException(ex.Message);
        }
        return GraphTools.Serialize(new { started = true, device = device.Key, module });
    }

    [McpServerTool(Name = "stop_run"), Description("Stops the current run.")]
    public string StopRun()
    {
        bool running = runs.IsRunning;
        runs.Stop();
        return GraphTools.Serialize(new { stopping = running });
    }

    [McpServerTool(Name = "get_run_status", ReadOnly = true), Description("Whether a run is in progress, its state, the node being run and the last steps.")]
    public string GetRunStatus([Description("Number of last steps to include.")] int steps = 20)
    {
        RunSession? session = runs.LastSession;
        return GraphTools.Serialize(new
        {
            running = runs.IsRunning,
            device = session?.DeviceKey,
            state = session?.State.ToString(),
            current = session?.Current is { } current ? new { current.Module, current.NodeId } : null,
            result = session?.Result is { } result ? new { state = result.State.ToString(), result.Result, result.Message, result.Steps } : null,
            steps = session?.History.Recent(Math.Clamp(steps, 0, 500)).Select(x => x.ToString()),
        });
    }

    [McpServerTool(Name = "get_run_log", ReadOnly = true), Description("Last lines of the run log.")]
    public string GetRunLog(int lines = 100)
        => GraphTools.Serialize(runs.Log.TakeLast(Math.Clamp(lines, 1, RunController.MaxLogEntries)).Select(x => x.ToString()));
}
