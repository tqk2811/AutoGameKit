using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AutoGameKit.Editor.ViewModels;
using Nodify;

namespace AutoGameKit.Editor;

/// <summary>
/// Main window. Code-behind only bridges view events the view model cannot bind: palette drag and drop,
/// double-clicks, Nodify selection events, log auto-scroll and the unsaved-changes prompt.
/// </summary>
public partial class MainWindow : Window
{
    private const string DragFormat = "AutoGameKit.Command";
    private Point _dragStart;

    public MainWindow()
    {
        InitializeComponent();
        ((INotifyCollectionChanged)LogList.Items).CollectionChanged += OnLogChanged;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (ViewModel is { } vm && !vm.ConfirmDiscard())
            e.Cancel = true;
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && LogList.Items.Count > 0)
            LogList.ScrollIntoView(LogList.Items[^1]);
    }

    private void OnPaletteMouseDown(object sender, MouseButtonEventArgs e) => _dragStart = e.GetPosition(null);

    private void OnPaletteMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || PaletteList.SelectedItem is not CommandItemViewModel item)
            return;
        Vector moved = e.GetPosition(null) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        DragDrop.DoDragDrop(PaletteList, new DataObject(DragFormat, item), DragDropEffects.Copy);
    }

    private void OnPaletteDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PaletteList.SelectedItem is CommandItemViewModel item)
        {
            Point center = Editor.ViewportLocation + new Vector(Editor.ViewportSize.Width / 2, Editor.ViewportSize.Height / 2);
            ViewModel?.AddNode(item, center);
        }
    }

    private void OnEditorDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) && ViewModel?.Graph is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnEditorDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is CommandItemViewModel item)
            ViewModel?.AddNode(item, Editor.GetLocationInsideEditor(e));
    }

    private void OnNodeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ItemContainer { DataContext: NodeViewModel node } && ViewModel?.Graph is { } graph)
        {
            graph.OpenNodeCommand.Execute(node);
            e.Handled = true;
        }
    }

    private void OnNodeSelectionChanged(object sender, RoutedEventArgs e)
    {
        // After the IsSelected binding pushed the value to the view model.
        Dispatcher.BeginInvoke(() => ViewModel?.Graph?.OnSelectionChanged());
    }

    private void OnIssueDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IssuesGrid.SelectedItem is IssueViewModel issue)
            ViewModel?.GoToIssueCommand.Execute(issue);
    }
}
