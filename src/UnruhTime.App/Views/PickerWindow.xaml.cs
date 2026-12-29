using System.Windows;
using System.Windows.Input;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

public partial class PickerWindow : Window
{
    private bool _closing;

    public PickerWindow(PickerViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += (_, _) =>
        {
            Activate();
            InputBox.Focus();
            Keyboard.Focus(InputBox);
        };

        // Clicking elsewhere closes the picker, like a popup.
        Deactivated += (_, _) => SafeClose();
    }

    private PickerViewModel ViewModel => (PickerViewModel)DataContext;

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                ViewModel.MoveSelection(1);
                ScrollToSelection();
                e.Handled = true;
                break;
            case Key.Up:
                ViewModel.MoveSelection(-1);
                ScrollToSelection();
                e.Handled = true;
                break;
            case Key.PageDown:
                ViewModel.MoveSelection(5);
                ScrollToSelection();
                e.Handled = true;
                break;
            case Key.PageUp:
                ViewModel.MoveSelection(-5);
                ScrollToSelection();
                e.Handled = true;
                break;
            case Key.Enter:
                var startNow = !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                if (ViewModel.Execute(startNow))
                {
                    SafeClose();
                }

                e.Handled = true;
                break;
            case Key.Escape:
                SafeClose();
                e.Handled = true;
                break;
        }
    }

    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        // The items are not focusable (the text box keeps the focus), so WPF does not select them on click.
        if (sender is FrameworkElement { DataContext: PickerItem item })
        {
            ViewModel.SelectedItem = item;
        }

        if (ViewModel.Execute(startNow: true))
        {
            SafeClose();
        }
        else
        {
            InputBox.Focus();
        }
    }

    private void ScrollToSelection()
    {
        if (ViewModel.SelectedItem is { } item)
        {
            ItemList.ScrollIntoView(item);
        }
    }

    private void SafeClose()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Close();
    }
}
