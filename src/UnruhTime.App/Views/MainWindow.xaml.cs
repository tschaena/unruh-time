using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    }

    public IRelayCommand FocusSearchCommand { get; }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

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
