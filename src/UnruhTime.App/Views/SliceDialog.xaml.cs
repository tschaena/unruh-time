using System.Windows;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Adds a slice (existing = null) or edits one. Saves itself; stays open on rule violations.</summary>
public partial class SliceDialog : Window
{
    private readonly UnruhApp _app;
    private readonly SliceInfo? _existing;
    private readonly IReadOnlyList<TaskChoice> _choices;

    public SliceDialog(UnruhApp app, SliceInfo? existing, TaskItem? task, DateOnly day, DateTimeOffset? start, DateTimeOffset? end, IReadOnlyList<TaskChoice> choices)
    {
        InitializeComponent();
        _app = app;
        _existing = existing;
        _choices = choices;
        Icon = AppIcons.WindowIcon;
        Title = existing is null ? "Add time slice" : "Edit time slice";

        TaskBox.ItemsSource = choices;
        TaskBox.SelectedItem = task is null ? null : choices.FirstOrDefault(c => c.TaskId == task.Id);
        TaskHint.Text = $"Type a new name to create a task in '{app.Phases.GetDefault().Name}'.";

        var zone = app.Clock.LocalTimeZone;
        DateBox.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        StartBox.Text = start is { } s ? TimeZoneInfo.ConvertTime(s, zone).ToString("HH:mm:ss") : string.Empty;
        EndBox.Text = end is { } e ? TimeZoneInfo.ConvertTime(e, zone).ToString("HH:mm:ss") : string.Empty;
        NoteBox.Text = existing?.Slice.Note ?? string.Empty;

        if (existing?.Slice.IsRunning == true)
        {
            TimeHint.Text = "This slice is running: leave the end empty to keep it running.";
        }

        Loaded += (_, _) =>
        {
            if (TaskBox.SelectedItem is null)
            {
                TaskBox.Focus();
            }
            else
            {
                StartBox.Focus();
                StartBox.SelectAll();
            }
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var zone = _app.Clock.LocalTimeZone;
            if (DateBox.SelectedDate is not { } date)
            {
                throw new UnruhException("Please choose a date.");
            }

            var day = DateOnly.FromDateTime(date);
            if (!TimeInput.TryParseOn(day, StartBox.Text, zone, out var start))
            {
                throw new UnruhException($"'{StartBox.Text}' is not a valid start time. Use HH:mm or HH:mm:ss.");
            }

            DateTimeOffset? end = null;
            if (!string.IsNullOrWhiteSpace(EndBox.Text))
            {
                if (!TimeInput.TryParseOn(day, EndBox.Text, zone, out var parsedEnd))
                {
                    throw new UnruhException($"'{EndBox.Text}' is not a valid end time. Use HH:mm or HH:mm:ss.");
                }

                // an end before the start means the slice runs past midnight
                end = parsedEnd <= start && TimeInput.TryParseOn(day.AddDays(1), EndBox.Text, zone, out var nextDay) ? nextDay : parsedEnd;
            }
            else if (_existing?.Slice.IsRunning != true)
            {
                throw new UnruhException("Please enter an end time.");
            }

            var taskId = TaskChoices.Resolve(_app, _choices, TaskBox.SelectedItem, TaskBox.Text);
            if (_existing is null)
            {
                _app.Slices.Add(taskId, start, end!.Value, NoteBox.Text);
            }
            else
            {
                _app.Slices.Update(_existing.Slice.Id, start, end, NoteBox.Text);
                if (taskId != _existing.Task.Id)
                {
                    _app.Slices.Reassign([_existing.Slice.Id], taskId);
                }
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
