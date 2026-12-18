using System.Windows;
using System.Windows.Input;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Small always-on-top window showing the running task. Drag to move; double-click opens the main window.</summary>
public partial class MiniWindow : Window
{
    public MiniWindow(MiniViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    /// <summary>Raised when the user hides the window from its context menu.</summary>
    public event EventHandler? HideRequested;

    /// <summary>Raised after the user dragged the window to a new place.</summary>
    public event EventHandler? Moved;

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInsideButton(source))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ((MiniViewModel)DataContext).OpenMainCommand.Execute(null);
            return;
        }

        DragMove();
        Moved?.Invoke(this, EventArgs.Empty);
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this, EventArgs.Empty);

    private static bool IsInsideButton(DependencyObject element)
    {
        for (var d = element; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase)
            {
                return true;
            }

            if (d is Window)
            {
                return false;
            }
        }

        return false;
    }
}
