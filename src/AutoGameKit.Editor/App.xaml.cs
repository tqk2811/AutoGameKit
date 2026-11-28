using System.Windows;
using AutoGameKit.Android;
using AutoGameKit.Android.Models;
using AutoGameKit.Device.Interfaces;
using AutoGameKit.Editor.Helpers;
using AutoGameKit.Editor.Mcp;
using AutoGameKit.Editor.Services;
using AutoGameKit.Editor.Settings;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Graph.Editing.Models;
using AutoGameKit.Runtime;
using AutoGameKit.Windows;

namespace AutoGameKit.Editor;

/// <summary>Composition root: builds the session, the run controller, the MCP server and the main window.</summary>
public partial class App : Application
{
    private EditorSettingsStore _settingsStore = null!;
    private EditorSettings _settings = new();
    private EditorSession? _session;
    private RunController? _runs;
    private McpServerHost? _mcp;
    private MainViewModel? _main;

    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(20);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShiftWheelScrolling.Register();
        _settingsStore = new EditorSettingsStore();
        _settings = _settingsStore.Load();

        _session = new EditorSession(CommandCatalog.CreateDefault(), EditAuthor.Human(Environment.UserName));
        IDeviceProvider[] providers =
        [
            new AdbDeviceProvider(new AndroidDeviceOptions { AdbPath = _settings.AdbPath }),
            new WindowDeviceProvider(),
        ];
        _runs = new RunController(_session, () => _settings, providers);
        _mcp = new McpServerHost(_session, _runs, () => _settings);

        MainWindow window = new();
        _main = new MainViewModel(_session, _runs, new WpfUiDispatcher(Dispatcher), new WpfDialogService(window),
            () => _settings, ApplySettingsAsync);
        window.DataContext = _main;
        MainWindow = window;
        window.Show();

        await RestartMcpAsync();
        string? project = e.Args.FirstOrDefault() ?? _settings.LastProjectDirectory;
        if (project is { } folder && Directory.Exists(folder) && File.Exists(Path.Combine(folder, "project.json")))
            _main.OpenProjectFolder(folder);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // WPF has no async exit hook: block here, the window is already closed. The disposal runs on the thread
        // pool so no continuation needs this (blocked) UI thread, and the wait is bounded so exit never hangs.
        McpServerHost? mcp = _mcp;
        RunController? runs = _runs;
        Task shutdown = Task.Run(async () =>
        {
            try
            {
                if (mcp is not null)
                    await mcp.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                if (runs is not null)
                    await runs.DisposeAsync().ConfigureAwait(false);
            }
        });
        try
        {
            shutdown.Wait(ShutdownTimeout);
        }
        catch (Exception)
        {
            // Shutting down: nothing left to report to.
        }
        _session?.Dispose();
        base.OnExit(e);
    }

    private async Task ApplySettingsAsync(EditorSettings settings)
    {
        EditorSettings old = _settings;
        _settings = settings;
        _settingsStore.Save(settings);
        if (old.McpEnabled != settings.McpEnabled || old.McpAddress != settings.McpAddress
            || old.McpPort != settings.McpPort || old.McpApiKeyProtected != settings.McpApiKeyProtected
            || old.McpRunOutsideLocalhost != settings.McpRunOutsideLocalhost)
        {
            await RestartMcpAsync();
        }
    }

    private async Task RestartMcpAsync()
    {
        if (_mcp is null || _main is null)
            return;
        await _mcp.StopAsync();
        if (!_settings.McpEnabled)
        {
            _main.SetMcpStatus("MCP: off");
            return;
        }
        try
        {
            await _mcp.StartAsync(_settings.McpAddress, _settings.McpPort, SecretProtector.Unprotect(_settings.McpApiKeyProtected));
            _main.SetMcpStatus($"MCP: {_mcp.Endpoint}");
        }
        catch (Exception ex)
        {
            _main.SetMcpStatus($"MCP failed: {ex.Message}");
        }
    }
}
