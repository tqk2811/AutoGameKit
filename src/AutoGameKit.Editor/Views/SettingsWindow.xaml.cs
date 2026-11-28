using System.Windows;
using AutoGameKit.Editor.ViewModels;

namespace AutoGameKit.Editor.Views;

/// <summary>Settings dialog; the password boxes are copied to the view model (they cannot be bound).</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _settings;

    public SettingsWindow(SettingsViewModel settings)
    {
        InitializeComponent();
        _settings = settings;
        DataContext = settings;
    }

    private void OnApiKeyChanged(object sender, RoutedEventArgs e) => _settings.ApiKey = ApiKeyBox.Password;

    private void OnMcpKeyChanged(object sender, RoutedEventArgs e) => _settings.McpApiKey = McpKeyBox.Password;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // Validated here so the dialog stays open on an error.
        if (_settings.TryBuild() is not null)
            DialogResult = true;
    }
}
