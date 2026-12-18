using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Time slices of one task, or the day view (all slices of one day with gaps).</summary>
public partial class SlicesWindow : Window
{
    private bool _restoring;

    public SlicesWindow(SlicesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Icon = AppIcons.WindowIcon;
        viewModel.OwnerWindow = this;

        // Task view: one task, so the task column is not needed; day view: one day, so no date column.
        if (viewModel.IsTaskView)
        {
            TaskColumn.Visibility = Visibility.Collapsed;
        }
        else
        {
            DateColumn.Visibility = Visibility.Collapsed;
        }

        viewModel.SelectionRestore += (_, rows) =>
        {
            _restoring = true;
            try
            {
                Grid.SelectedItems.Clear();
                foreach (var row in rows)
                {
                    Grid.SelectedItems.Add(row);
                }
            }
            finally
            {
                _restoring = false;
            }

            ViewModel.SetSelection(Grid.SelectedItems.Cast<SliceRow>().ToList());
        };
        viewModel.TaskGone += (_, _) => Close();
        Closed += (_, _) => viewModel.Detach();
        Loaded += (_, _) =>
        {
            // scroll to the most recent slice
            if (viewModel.Rows.Count > 0)
            {
                Grid.ScrollIntoView(viewModel.Rows[^1]);
            }
        };
    }

    public SlicesViewModel ViewModel => (SlicesViewModel)DataContext;

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_restoring)
        {
            ViewModel.SetSelection(Grid.SelectedItems.Cast<SliceRow>().ToList());
        }
    }

    private void Row_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridRow { DataContext: SliceRow row })
        {
            ViewModel.SetSelection([row]);
            ViewModel.EditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                ViewModel.EditCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete:
                ViewModel.DeleteCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
