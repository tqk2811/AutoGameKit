using System.Windows;
using AutoGameKit.Editor.Services.Interfaces;
using AutoGameKit.Editor.ViewModels;
using AutoGameKit.Editor.Views;
using Microsoft.Win32;

namespace AutoGameKit.Editor.Services;

public sealed class WpfDialogService(Window owner) : IDialogService
{
    public string? PickFolder(string title)
    {
        OpenFolderDialog dialog = new() { Title = title };
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }

    public string? AskText(string title, string prompt, string initial = "")
    {
        InputDialog dialog = new(title, prompt, initial) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    public bool ShowSettings(SettingsViewModel settings)
    {
        SettingsWindow window = new(settings) { Owner = owner };
        return window.ShowDialog() == true;
    }

    public bool? AskYesNoCancel(string title, string message)
        => MessageBox.Show(owner, message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    public void ShowError(string title, string message)
        => MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
}
