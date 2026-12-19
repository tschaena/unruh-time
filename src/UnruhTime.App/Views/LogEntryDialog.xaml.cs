using System.Windows;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>A choice of the slice box: a slice of the task on the chosen day, or none.</summary>
public sealed record SliceChoice(long? SliceId, string Text);

/// <summary>Adds a log entry (existing = null) or edits one. Saves itself; stays open on errors.</summary>
public partial class LogEntryDialog : Window
{
    private readonly UnruhApp _app;
    private readonly LogEntryInfo? _existing;
    private readonly IReadOnlyList<TaskChoice> _choices;
    private readonly DateTimeOffset _at;
    private long? _wantedSlice;

    private LogEntryDialog(UnruhApp app, LogEntryInfo? existing, TaskItem? task, DateTimeOffset at, long? sliceId)
    {
        InitializeComponent();
        _app = app;
        _existing = existing;
        _at = existing?.Entry.At ?? at;
        _wantedSlice = existing is null ? sliceId : existing.Entry.SliceId;
        Icon = AppIcons.WindowIcon;
        Title = existing is null ? "Add log entry" : "Edit log entry";
        SaveButton.Content = existing is null ? "Add" : "Save";

        task ??= existing?.Task;
        _choices = TaskChoices.Load(app, include: task);
        TaskBox.ItemsSource = _choices;
        TaskBox.SelectedItem = task is null ? null : _choices.FirstOrDefault(c => c.TaskId == task.Id);
        TaskHint.Text = $"Type a new name to create a task in '{app.Phases.GetDefault().Name}'.";

        DateBox.SelectedDate = TimeZoneInfo.ConvertTime(_at, app.Clock.LocalTimeZone).Date;
        EntryBox.Text = existing?.Entry.Text ?? string.Empty;
        TaskBox.SelectionChanged += (_, _) => LoadSlices();
        TaskBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new System.Windows.Controls.TextChangedEventHandler((_, _) => LoadSlices()));
        SliceBox.SelectionChanged += (_, _) =>
        {
            if (SliceBox.SelectedItem is SliceChoice c)
            {
                _wantedSlice = c.SliceId;
            }
        };
        LoadSlices();

        Loaded += (_, _) =>
        {
            Activate();
            if (TaskBox.SelectedItem is null && existing is null && task is null)
            {
                TaskBox.Focus();
            }
            else
            {
                EntryBox.Focus();
                EntryBox.SelectAll();
            }
        };
    }

    /// <summary>
    /// Shows the dialog to add an entry for <paramref name="task"/> (null: choose one) on the day of
    /// <paramref name="at"/> (default: now), in <paramref name="sliceId"/> (default: the task's slice at
    /// that time). Returns true if an entry was added.
    /// </summary>
    public static bool ShowAdd(UnruhApp app, Window? owner, TaskItem? task, DateTimeOffset? at = null, long? sliceId = null)
    {
        var when = at ?? app.Clock.GetUtcNow();
        if (sliceId is null && task is not null)
        {
            sliceId = app.Slices.OfTask(task.Id)
                .FirstOrDefault(s => s.Slice.Start <= when && (s.Slice.End is not { } e || e > when))?.Slice.Id;
        }

        return Open(new LogEntryDialog(app, null, task, when, sliceId), owner);
    }

    /// <summary>Shows the dialog to edit an entry. Returns true if it was saved.</summary>
    public static bool ShowEdit(UnruhApp app, Window? owner, LogEntryInfo entry)
        => Open(new LogEntryDialog(app, entry, null, entry.Entry.At, entry.Entry.SliceId), owner);

    private static bool Open(LogEntryDialog dialog, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }
        else
        {
            // opened from the mini window or the tray: stay in front of other programs
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
            dialog.ShowInTaskbar = true;
        }

        return dialog.ShowDialog() == true;
    }

    private void DateBox_SelectedDateChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (IsInitialized && _app is not null)
        {
            LoadSlices();
        }
    }

    /// <summary>Fills the slice box with the chosen task's slices on the chosen day.</summary>
    private void LoadSlices()
    {
        if (_app is null)
        {
            return;
        }

        var keep = _wantedSlice;
        var items = new List<SliceChoice> { new(null, "No slice") };
        var taskId = TaskBox.SelectedItem is TaskChoice c && c.Display == TaskBox.Text ? c.TaskId : (long?)null;
        if (taskId is { } id && DateBox.SelectedDate is { } date)
        {
            var zone = _app.Clock.LocalTimeZone;
            var (from, to) = _app.Slices.DayRange(DateOnly.FromDateTime(date));
            foreach (var s in _app.Slices.Between(from, to).Where(s => s.Task.Id == id))
            {
                var end = s.Slice.End is { } e ? TimeZoneInfo.ConvertTime(e, zone).ToString("HH:mm") : "now";
                var note = s.Slice.Note is { } n ? $"  ·  {n}" : string.Empty;
                items.Add(new SliceChoice(s.Slice.Id, $"{TimeZoneInfo.ConvertTime(s.Slice.Start, zone):HH:mm} – {end}{note}"));
            }
        }

        SliceBox.ItemsSource = items;
        SliceBox.SelectedItem = items.FirstOrDefault(i => i.SliceId == keep) ?? items[0];
        _wantedSlice = keep; // keep the wish while the task or day is changed back and forth
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (DateBox.SelectedDate is not { } date)
            {
                throw new UnruhException("Please choose a day.");
            }

            var day = DateOnly.FromDateTime(date);
            var sliceId = (SliceBox.SelectedItem as SliceChoice)?.SliceId;
            var task = TaskChoices.Resolve(_choices, TaskBox.SelectedItem, TaskBox.Text);
            if (_existing is null)
            {
                var (from, to) = _app.Log.DayRange(day);
                var at = _at >= from && _at < to ? _at : from.AddHours(12);
                if (at > _app.Clock.GetUtcNow() && sliceId is null)
                {
                    at = _app.Clock.GetUtcNow();
                }

                _app.Log.Add(task, EntryBox.Text, at, sliceId, inferSlice: false);
            }
            else
            {
                _app.Log.Update(_existing.Entry.Id, EntryBox.Text, task, sliceId, day);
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
