using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        FocusSearchCommand = new RelayCommand(() =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        });
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old)
            {
                old.PropertyChanged -= ViewModel_PropertyChanged;
            }

            if (e.NewValue is MainViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
                vm.TaskRevealed += (_, row) => Dispatcher.BeginInvoke(() =>
                {
                    TaskGrid.UpdateLayout();
                    TaskGrid.ScrollIntoView(row);
                    TaskGrid.Focus();
                }, System.Windows.Threading.DispatcherPriority.Loaded);
                ApplySlicesPanel();
            }
        };
    }

    public IRelayCommand FocusSearchCommand { get; }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSlicesPanelOpen))
        {
            ApplySlicesPanel();
        }
    }

    /// <summary>Narrowest the time slices panel gets, unless the window leaves less room.</summary>
    private const double MinSlicesPanelWidth = 260;

    /// <summary>The element that hosts the Tasks tab's content; its width is the room for list and panel.</summary>
    private FrameworkElement? _tasksTabHost;

    /// <summary>Shows or hides the time slices panel beside the task list, at its remembered width.</summary>
    private void ApplySlicesPanel()
    {
        var open = ViewModel.IsSlicesPanelOpen;
        SlicesSplitter.Visibility = SlicesPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = open ? GridLength.Auto : new GridLength(0);
        FitSlicesPanel();
    }

    /// <summary>Gives the panel its remembered width, but never so much that the task list gets too narrow.</summary>
    private void FitSlicesPanel()
    {
        if (!ViewModel.IsSlicesPanelOpen)
        {
            SlicesColumn.MinWidth = 0;
            SlicesColumn.Width = new GridLength(0);
            return;
        }

        // The tab's container, not the grid: the grid reports its minimum width when the window is narrower.
        var available = _tasksTabHost?.ActualWidth ?? 0;
        var room = available > 0
            ? Math.Max(0, available - TaskListColumn.MinWidth - SlicesSplitter.Width)
            : double.MaxValue; // not laid out yet: the host's SizeChanged fits it
        SlicesColumn.MinWidth = Math.Min(MinSlicesPanelWidth, room);
        SlicesColumn.Width = new GridLength(Math.Min(ViewModel.SlicesPanelWidth, room));
    }

    private void TasksTabGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_tasksTabHost is not null)
        {
            _tasksTabHost.SizeChanged -= TasksTabHost_SizeChanged;
        }

        _tasksTabHost = VisualTreeHelper.GetParent(TasksTabGrid) as FrameworkElement;
        if (_tasksTabHost is not null)
        {
            _tasksTabHost.SizeChanged += TasksTabHost_SizeChanged;
        }

        FitSlicesPanel();
    }

    private void TasksTabHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            FitSlicesPanel();
        }
    }

    private void SlicesSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
        => ViewModel.SlicesPanelWidth = SlicesColumn.ActualWidth;

    private void PhaseMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (ImportDialog.IsImportFile(e.Data, out _))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (ImportDialog.IsImportFile(e.Data, out var path))
        {
            e.Handled = true;
            // Let the drop finish before the dialog opens, so Explorer is not blocked.
            Dispatcher.BeginInvoke(() => ViewModel.ImportTasksFrom(path));
        }
    }

    private void TaskRow_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridRow { DataContext: TaskRow row })
        {
            ViewModel.StartStopCommand.Execute(row);
            e.Handled = true;
        }
    }

    private void TaskGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when ViewModel.SelectedTask is { } row:
                ViewModel.StartStopCommand.Execute(row);
                e.Handled = true;
                break;
            case Key.Delete when ViewModel.SelectedTask is { } row:
                ViewModel.DeleteTaskCommand.Execute(row);
                e.Handled = true;
                break;
        }
    }
}
