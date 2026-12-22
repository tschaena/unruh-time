using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>
/// Moves through the days: arrows, the date and "Today". A click on the date opens a popup with a
/// calendar and a box to type a date.
/// </summary>
public partial class DayNavigator : UserControl
{
    public DayNavigator() => InitializeComponent();

    private void DateButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not IDayNavigation { PickedDate: { } day })
        {
            return;
        }

        DateBox.Text = day.ToString("d", CultureInfo.CurrentCulture);
        DateError.Visibility = Visibility.Collapsed;
        Calendar.DisplayMode = CalendarMode.Month;
        Calendar.SelectedDate = day;
        Calendar.DisplayDate = day;
        DatePopup.IsOpen = true;
        Dispatcher.BeginInvoke(() =>
        {
            DateBox.Focus();
            DateBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void Pick(DateTime day)
    {
        if (DataContext is IDayNavigation navigation)
        {
            navigation.PickedDate = day;
        }

        DatePopup.IsOpen = false;
    }

    /// <summary>A click on a day picks it; clicks on the month and year buttons only browse.</summary>
    private void Calendar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        for (var element = e.OriginalSource as DependencyObject; element is Visual; element = VisualTreeHelper.GetParent(element))
        {
            if (element is CalendarDayButton { DataContext: DateTime day })
            {
                Mouse.Capture(null); // the calendar keeps the mouse otherwise
                Pick(day);
                return;
            }
        }
    }

    /// <summary>Enter picks the typed date (or the day chosen with the arrow keys), Esc closes.</summary>
    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DatePopup.IsOpen = false;
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        if (!DateBox.IsKeyboardFocused)
        {
            if (Calendar.SelectedDate is { } selected)
            {
                Pick(selected);
            }
        }
        else if (DateTime.TryParse(DateBox.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var typed))
        {
            Pick(typed.Date);
        }
        else
        {
            DateError.Visibility = Visibility.Visible;
        }
    }

    private void Popup_Closed(object? sender, EventArgs e) => DateButton.Focus();
}
