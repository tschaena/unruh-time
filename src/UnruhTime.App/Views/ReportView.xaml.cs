using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace UnruhTime.App.Views;

/// <summary>The report tab: planned vs. actual of a phase.</summary>
public partial class ReportView : UserControl
{
    public ReportView() => InitializeComponent();

    /// <summary>The export button opens its menu on a normal click.</summary>
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
