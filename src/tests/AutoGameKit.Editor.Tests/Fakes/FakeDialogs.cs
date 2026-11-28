using AutoGameKit.Editor.Services.Interfaces;
using AutoGameKit.Editor.ViewModels;

namespace AutoGameKit.Editor.Tests.Fakes;

/// <summary>Answers dialogs from queued values; errors are recorded.</summary>
internal sealed class FakeDialogs : IDialogService
{
    public Queue<string?> Texts { get; } = new();

    public Queue<string?> Folders { get; } = new();

    public bool? YesNoCancel { get; set; } = false;

    public List<string> Errors { get; } = [];

    public string? PickFolder(string title) => Folders.Count > 0 ? Folders.Dequeue() : null;

    public string? AskText(string title, string prompt, string initial = "") => Texts.Count > 0 ? Texts.Dequeue() : null;

    public bool ShowSettings(SettingsViewModel settings) => false;

    /// <summary>Runs while the save/discard question is shown (e.g. an agent change arriving meanwhile).</summary>
    public Action? WhileAsking { get; set; }

    public bool? AskYesNoCancel(string title, string message)
    {
        WhileAsking?.Invoke();
        return YesNoCancel;
    }

    public void ShowError(string title, string message) => Errors.Add($"{title}: {message}");
}
