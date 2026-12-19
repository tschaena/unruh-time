using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

public partial class LogView : UserControl
{
    private LogViewModel? _viewModel;

    public LogView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.FocusInputRequested -= OnFocusInputRequested;
            }

            _viewModel = DataContext as LogViewModel;
            if (_viewModel is not null)
            {
                _viewModel.FocusInputRequested += OnFocusInputRequested;
            }
        };
    }

    private void OnFocusInputRequested(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() =>
        {
            InputBox.Focus();
            Keyboard.Focus(InputBox);
            InputBox.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Input);

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel?.AddCommand.CanExecute(null) == true)
        {
            _viewModel.AddCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            InputBox.Clear();
            e.Handled = true;
        }
    }

    private void EntryList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Delete:
                _viewModel?.DeleteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F2:
            case Key.Enter:
                _viewModel?.EditCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void Entry_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        _viewModel?.EditCommand.Execute(null);
        e.Handled = true;
    }
}
