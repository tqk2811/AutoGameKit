using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AutoGameKit.Editor.Helpers;

/// <summary>Shift + mouse wheel scrolls lists and grids horizontally (registered once for the whole app).</summary>
public static class ShiftWheelScrolling
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered)
            return;
        _registered = true;
        foreach (Type type in new[] { typeof(ListBox), typeof(DataGrid), typeof(TreeView) })
            EventManager.RegisterClassHandler(type, UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Shift || sender is not DependencyObject element)
            return;
        ScrollViewer? viewer = FindScrollViewer(element);
        if (viewer is null || viewer.ScrollableWidth <= 0)
            return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer viewer)
            return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(element, i)) is { } found)
                return found;
        }
        return null;
    }
}
