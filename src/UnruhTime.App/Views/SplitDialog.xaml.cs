using System.Windows;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Splits a slice at a time and gives the part before or after to another task.</summary>
public partial class SplitDialog : Window
{
    private readonly UnruhApp _app;
    private readonly SliceInfo _slice;
    private readonly IReadOnlyList<TaskChoice> _choices;

    public SplitDialog(UnruhApp app, SliceInfo slice, IReadOnlyList<TaskChoice> choices)
    {
        InitializeComponent();
        _app = app;
        _slice = slice;
        _choices = choices.Where(c => c.TaskId != slice.Task.Id).ToList();
        Icon = AppIcons.WindowIcon;

        var zone = app.Clock.LocalTimeZone;
        var now = app.Clock.GetUtcNow();
        var start = TimeZoneInfo.ConvertTime(slice.Slice.Start, zone);
        var end = TimeZoneInfo.ConvertTime(slice.Slice.End ?? now, zone);
        SliceText.Text = $"{slice.Task.Name}:  {start:ddd dd.MM. HH:mm} – {(slice.Slice.IsRunning ? "now" : end.ToString("HH:mm"))}  ({Duration.FormatHm(end - start)})";

        // default split time: the middle, rounded to 5 minutes
        var middle = start + (end - start) / 2;
        var rounded = new DateTimeOffset(middle.Year, middle.Month, middle.Day, middle.Hour, middle.Minute / 5 * 5, 0, middle.Offset);
        AtBox.Text = (rounded > start ? rounded : middle).ToString("HH:mm");

        TaskBox.ItemsSource = _choices;
        TaskHint.Text = $"Type a new name to create a task in '{app.Phases.GetDefault().Name}'.";
        Loaded += (_, _) =>
        {
            AtBox.Focus();
            AtBox.SelectAll();
        };
    }

    private void Split_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var zone = _app.Clock.LocalTimeZone;
            var startDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_slice.Slice.Start, zone).Date);
            if (!TimeInput.TryParseOn(startDay, AtBox.Text, zone, out var at))
            {
                throw new UnruhException($"'{AtBox.Text}' is not a valid time. Use HH:mm.");
            }

            // slices running past midnight: a time before the start means the next day
            if (at <= _slice.Slice.Start && TimeInput.TryParseOn(startDay.AddDays(1), AtBox.Text, zone, out var nextDay))
            {
                at = nextDay;
            }

            var taskId = TaskChoices.Resolve(_app, _choices, TaskBox.SelectedItem, TaskBox.Text);
            if (AfterRadio.IsChecked == true)
            {
                _app.Slices.Split(_slice.Slice.Id, at, afterTaskId: taskId);
            }
            else
            {
                _app.Slices.Split(_slice.Slice.Id, at, beforeTaskId: taskId);
            }

            DialogResult = true;
        }
        catch (UnruhException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
