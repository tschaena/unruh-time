using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Colour swatch of a tag's chart slot; invisible while the tag is not shown.</summary>
public sealed class SlotBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int slot and >= 0
            ? new SolidColorBrush(WeekChart.SlotColor((FrameworkElement)Application.Current.MainWindow, slot))
            : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public partial class TagsView : UserControl
{
    public TagsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is TagsViewModel old)
            {
                old.ChartChanged -= ChartChanged;
            }

            if (e.NewValue is TagsViewModel vm)
            {
                vm.ChartChanged += ChartChanged;
                ChartChanged(vm, EventArgs.Empty);
            }
        };
    }

    private TagsViewModel? Vm => DataContext as TagsViewModel;

    private void ChartChanged(object? sender, EventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        Chart.SetData(vm.WeekLabels, vm.Series);
        TableGrid.Columns.Clear();
        for (var i = 0; i < vm.TableHeaders.Count; i++)
        {
            var right = new Style(typeof(TextBlock));
            right.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right));
            right.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(4, 0, 12, 0)));
            TableGrid.Columns.Add(new DataGridTextColumn
            {
                Header = vm.TableHeaders[i],
                Binding = new Binding($"[{i}]"),
                ElementStyle = right,
                Width = i == 0 ? 96 : new DataGridLength(1, DataGridLengthUnitType.Star, 80, 200),
            });
        }

        TableGrid.ItemsSource = vm.Table;
        PeriodColumn.Header = vm.PeriodHeader;
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: TagRow row } box)
        {
            Vm?.SetShown(row, box.IsChecked == true);
            box.IsChecked = row.IsShown; // stays unticked when the chart is full
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => Run(sender, Vm?.RenameCommand);

    private void Merge_Click(object sender, RoutedEventArgs e) => Run(sender, Vm?.MergeIntoCommand);

    private void Archive_Click(object sender, RoutedEventArgs e) => Run(sender, Vm?.ToggleArchivedCommand);

    private void Delete_Click(object sender, RoutedEventArgs e) => Run(sender, Vm?.DeleteCommand);

    private static void Run(object sender, System.Windows.Input.ICommand? command)
    {
        if (sender is MenuItem { DataContext: TagRow row } && command?.CanExecute(row) == true)
        {
            command.Execute(row);
        }
    }

    /// <summary>The export button opens its menu on a normal click.</summary>
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void TagList_KeyDown(object sender, KeyEventArgs e)
    {
        if (TagList.SelectedItem is not TagRow row || Vm is null)
        {
            return;
        }

        if (e.Key == Key.F2 && Vm.RenameCommand.CanExecute(row))
        {
            Vm.RenameCommand.Execute(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && Vm.DeleteCommand.CanExecute(row))
        {
            Vm.DeleteCommand.Execute(row);
            e.Handled = true;
        }
    }
}
