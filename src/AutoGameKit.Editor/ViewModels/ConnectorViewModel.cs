using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>An input (<see cref="Branch"/> null) or one output branch of a node.</summary>
public sealed partial class ConnectorViewModel : ObservableObject
{
    [ObservableProperty]
    private Point _anchor;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _title;

    public ConnectorViewModel(NodeViewModel node, string? branch, string title, bool unconnectedMeansStuck = false)
    {
        Node = node;
        Branch = branch;
        _title = title;
        UnconnectedMeansStuck = unconnectedMeansStuck;
    }

    public NodeViewModel Node { get; }

    /// <summary>Branch id of an output; null for the input.</summary>
    public string? Branch { get; }

    public bool IsInput => Branch is null;

    /// <summary>Leaving this output unconnected makes the run stuck (shown in another colour).</summary>
    public bool UnconnectedMeansStuck { get; set; }

    public override string ToString() => IsInput ? $"{Node.Id}.in" : $"{Node.Id}.{Branch}";
}
