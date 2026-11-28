using System.Text.Json;
using AutoGameKit.Editor.Helpers;
using AutoGameKit.Graph.Commands.Enums;
using AutoGameKit.Graph.Commands.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>
/// One parameter of the selected node, shown according to its <see cref="ParameterKind"/>: a check box for
/// booleans, a list for enums and modules, a text box otherwise. Setting a value commits it through the
/// callback; text that does not parse is not committed and shows <see cref="InputError"/>.
/// </summary>
public sealed partial class ParameterViewModel : ObservableObject
{
    private readonly Action<string, JsonElement?> _commit;
    private bool _refreshing;

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string? _inputError;

    [ObservableProperty]
    private string? _validationError;

    public ParameterViewModel(ParameterDefinition definition, IReadOnlyList<string> choices, Action<string, JsonElement?> commit)
    {
        Definition = definition;
        Choices = choices;
        _commit = commit;
    }

    public ParameterDefinition Definition { get; }

    public string Name => Definition.Name;

    public string Label => Definition.Required ? Definition.DisplayName + " *" : Definition.DisplayName;

    public string ToolTip => $"{Definition.Name} ({Definition.Kind}){(Definition.Description is null ? "" : ": " + Definition.Description)}";

    public ParameterKind Kind => Definition.Kind;

    public bool IsBoolean => Kind == ParameterKind.Boolean;

    /// <summary>Enum values, or the module names for a module parameter.</summary>
    public IReadOnlyList<string> Choices { get; }

    public bool IsChoice => Kind is ParameterKind.Enum or ParameterKind.Module;

    public bool IsText => !IsBoolean && !IsChoice;

    public string? Error => InputError ?? ValidationError;

    public bool? BoolValue
    {
        get => bool.TryParse(Text, out bool value) ? value : null;
        set => Text = value is null ? "" : value.Value ? "true" : "false";
    }

    /// <summary>Shows the model value without committing it.</summary>
    internal void Refresh(JsonElement? value, string? validationError)
    {
        _refreshing = true;
        try
        {
            Text = ParameterText.Format(Kind, value);
            InputError = null;
            ValidationError = validationError;
        }
        finally
        {
            _refreshing = false;
        }
    }

    partial void OnTextChanged(string value)
    {
        OnPropertyChanged(nameof(BoolValue));
        if (_refreshing)
            return;
        if (ParameterText.TryParse(Kind, value, out JsonElement? parsed, out string? error))
        {
            InputError = null;
            _commit(Name, parsed);
        }
        else
        {
            InputError = error;
        }
    }

    partial void OnInputErrorChanged(string? value) => OnPropertyChanged(nameof(Error));

    partial void OnValidationErrorChanged(string? value) => OnPropertyChanged(nameof(Error));
}
