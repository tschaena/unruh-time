using System.Windows;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Adds a log entry (existing = null) or edits one. Saves itself; stays open on errors.</summary>
public partial class LogEntryDialog : Window
{
    private readonly UnruhApp _app;
    private readonly LogEntryInfo? _existing;
    private readonly IReadOnlyList<TaskChoice> _choices;

    private LogEntryDialog(UnruhApp app, LogEntryInfo? existing, TaskItem? task, DateTimeOffset at)
    {
        InitializeComponent();
        _app = app;
        _existing = existing;
        Icon = AppIcons.WindowIcon;
        Title = existing is null ? "Add log entry" : "Edit log entry";
        SaveButton.Content = existing is null ? "Add" : "Save";

        task ??= existing?.Task;
        _choices = TaskChoices.Load(app, include: task);
        TaskBox.ItemsSource = _choices;
        TaskBox.SelectedItem = task is null ? null : _choices.FirstOrDefault(c => c.TaskId == task.Id);
        TaskHint.Text = $"Type a new name to create a task in '{app.Phases.GetDefault().Name}'.";

        var local = TimeZoneInfo.ConvertTime(existing?.Entry.At ?? at, app.Clock.LocalTimeZone);
        DateBox.SelectedDate = local.Date;
        TimeBox.Text = local.ToString("HH:mm");
        EntryBox.Text = existing?.Entry.Text ?? string.Empty;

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
    /// Shows the dialog to add an entry for <paramref name="task"/> (null: choose one) at
    /// <paramref name="at"/> (default: now). Returns true if an entry was added.
    /// </summary>
    public static bool ShowAdd(UnruhApp app, Window? owner, TaskItem? task, DateTimeOffset? at = null)
        => Open(new LogEntryDialog(app, null, task, at ?? app.Clock.GetUtcNow()), owner);

    /// <summary>Shows the dialog to edit an entry. Returns true if it was saved.</summary>
    public static bool ShowEdit(UnruhApp app, Window? owner, LogEntryInfo entry)
        => Open(new LogEntryDialog(app, entry, null, entry.Entry.At), owner);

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
            var timeText = string.IsNullOrWhiteSpace(TimeBox.Text) ? "12:00" : TimeBox.Text;
            if (!TimeInput.TryParseOn(day, timeText, zone, out var at))
            {
                throw new UnruhException($"'{TimeBox.Text}' is not a valid time. Use HH:mm.");
            }

            var task = TaskChoices.Resolve(_choices, TaskBox.SelectedItem, TaskBox.Text);
            if (_existing is null)
            {
                _app.Log.Add(task, EntryBox.Text, at);
            }
            else
            {
                _app.Log.Update(_existing.Entry.Id, EntryBox.Text, at, task);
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
