using AutoGameKit.Editor.ViewModels;

namespace AutoGameKit.Editor.Services.Interfaces;

/// <summary>Dialogs the view models ask for; replaced by a fake in tests.</summary>
public interface IDialogService
{
    /// <summary>Folder chosen by the user, or null when cancelled.</summary>
    string? PickFolder(string title);

    /// <summary>Text typed by the user, or null when cancelled.</summary>
    string? AskText(string title, string prompt, string initial = "");

    /// <summary>True when the user accepted the settings.</summary>
    bool ShowSettings(SettingsViewModel settings);

    /// <summary>Yes = true, No = false, Cancel = null.</summary>
    bool? AskYesNoCancel(string title, string message);

    void ShowError(string title, string message);
}
