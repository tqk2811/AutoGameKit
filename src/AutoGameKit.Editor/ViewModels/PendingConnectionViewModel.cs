using CommunityToolkit.Mvvm.ComponentModel;

namespace AutoGameKit.Editor.ViewModels;

/// <summary>Data context of the connection being dragged (Nodify's PendingConnection).</summary>
public sealed partial class PendingConnectionViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isVisible;
}
