using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.Views;

namespace UnruhTime.App.ViewModels;

/// <summary>A log entry in the log tab.</summary>
public sealed record LogRow(LogEntryInfo Info, string TimeText, string Group)
{
    public long Id => Info.Entry.Id;

    public string Text => Info.Entry.Text;
}

/// <summary>
/// The log tab: what was done on a day, grouped by task, with an input line for new entries (for the
/// running task unless another one is chosen) and the day as Markdown for a daily journal.
/// </summary>
public sealed partial class LogViewModel : ObservableObject
{
    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private long? _lastRunningId;
    private string _loadedKey = string.Empty;

    public LogViewModel(UnruhApp app, ChangeNotifier notifier)
    {
        _app = app;
        _notifier = notifier;
        Day = LocalToday();
        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        EntriesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LogRow.Group)));
        Reload();
    }

    public ObservableCollection<LogRow> Entries { get; } = [];

    public ICollectionView EntriesView { get; }

    /// <summary>Tasks for the task box of the input line.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TaskChoice> TaskChoices { get; private set; } = [];

    [ObservableProperty]
    public partial TaskChoice? SelectedTaskChoice { get; set; }

    [ObservableProperty]
    public partial string TaskText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DeleteCommand))]
    public partial LogRow? SelectedEntry { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsToday))]
    public partial DateOnly Day { get; set; }

    public bool IsToday => Day == LocalToday();

    public string Heading => Day.ToString("dddd, d MMMM yyyy");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyMarkdownCommand))]
    public partial string Markdown { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasEntries { get; private set; }

    /// <summary>Raised to put the keyboard focus into the input line.</summary>
    public event EventHandler? FocusInputRequested;

    partial void OnDayChanged(DateOnly value)
    {
        Status = string.Empty;
        Reload();
    }

    /// <summary>Re-reads the day's entries and the task list; keeps selection and the chosen task.</summary>
    public void Reload()
    {
        var entries = _app.Log.OnDay(Day);
        var running = _app.Tracking.GetRunning();

        var choices = ViewModels.TaskChoices.Load(_app, include: running?.Task);
        if (!choices.Select(c => c.Display).SequenceEqual(TaskChoices.Select(c => c.Display)))
        {
            var keepText = TaskText;
            TaskChoices = choices;
            TaskText = keepText;
        }

        // The input line follows the running task, unless the user picked another one since it changed.
        if (running?.Task.Id != _lastRunningId)
        {
            _lastRunningId = running?.Task.Id;
            if (running is not null)
            {
                SelectedTaskChoice = TaskChoices.FirstOrDefault(c => c.TaskId == running.Task.Id);
                TaskText = SelectedTaskChoice?.Display ?? TaskText;
            }
        }

        var key = string.Join("|", entries.Select(e => $"{e.Entry.Id}:{e.Entry.TaskId}:{e.Entry.At.ToUnixTimeSeconds()}:{e.Entry.Text}:{JournalMarkdown.Heading(e.Task)}:{e.Phase.Name}"));
        if (key == _loadedKey && Entries.Count == entries.Count)
        {
            return;
        }

        _loadedKey = key;
        var selectedId = SelectedEntry?.Id;
        var zone = _app.Clock.LocalTimeZone;
        Entries.Clear();
        foreach (var e in entries)
        {
            var group = e.Phase.IsDefault ? e.Task.Name : $"{e.Task.Name}  ·  {e.Phase.Name}";
            if (e.Task.JournalLink is { } link)
            {
                group += $"   [[{link}]]";
            }

            Entries.Add(new LogRow(e, TimeZoneInfo.ConvertTime(e.Entry.At, zone).ToString("HH:mm"), group));
        }

        SelectedEntry = Entries.FirstOrDefault(r => r.Id == selectedId);
        HasEntries = Entries.Count > 0;
        Markdown = JournalMarkdown.Format(entries);
    }

    private bool CanAdd() => !string.IsNullOrWhiteSpace(NewText);

    /// <summary>Adds the input line as an entry for the chosen task, now (or on the shown day).</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        try
        {
            var task = ViewModels.TaskChoices.Resolve(TaskChoices, SelectedTaskChoice, TaskText);
            _app.Log.Add(task, NewText, IsToday ? null : AtOnShownDay());
            NewText = string.Empty;
            Status = string.Empty;
        }
        catch (UnruhException ex)
        {
            Status = ex.Message;
        }

        _notifier.Notify();
    }

    /// <summary>For a past day: after the day's last entry, so the new one comes last.</summary>
    private DateTimeOffset AtOnShownDay()
    {
        var (from, to) = _app.Log.DayRange(Day);
        var last = Entries.Select(r => r.Info.Entry.At).DefaultIfEmpty(from.AddHours(17)).Max();
        var at = last.AddMinutes(1);
        return at < to ? at : to.AddSeconds(-1);
    }

    private bool HasSelection() => SelectedEntry is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Edit()
    {
        if (SelectedEntry is { } row && LogEntryDialog.ShowEdit(_app, Owner, row.Info))
        {
            _notifier.Notify();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (SelectedEntry is not { } row)
        {
            return;
        }

        var answer = MessageBox.Show(Owner!, $"Delete the log entry \"{row.Text}\"?", "Delete log entry",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            _app.Log.Delete([row.Id]);
        }
        catch (UnruhException ex)
        {
            Status = ex.Message;
        }

        _notifier.Notify();
    }

    /// <summary>Opens the dialog for an entry with any task, date and time.</summary>
    [RelayCommand]
    private void AddWithDialog()
    {
        var task = SelectedTaskChoice is { } c ? _app.Tasks.Get(c.TaskId) : null;
        if (LogEntryDialog.ShowAdd(_app, Owner, task, IsToday ? null : AtOnShownDay()))
        {
            _notifier.Notify();
        }
    }

    private bool CanCopy() => Markdown.Length > 0;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void CopyMarkdown()
    {
        if (ClipboardText.TrySet(Markdown))
        {
            Status = $"Copied {Entries.Count} entr{(Entries.Count == 1 ? "y" : "ies")} as Markdown.";
        }
        else
        {
            Status = "The clipboard is in use by another program. Please try again.";
        }
    }

    [RelayCommand]
    private void PreviousDay() => Day = Day.AddDays(-1);

    [RelayCommand]
    private void NextDay() => Day = Day.AddDays(1);

    [RelayCommand]
    public void Today() => Day = LocalToday();

    /// <summary>Shows today and puts the focus into the input line, for the given task (null: keep).</summary>
    public void StartEntry(TaskItem? task)
    {
        Today();
        Reload();
        if (task is not null && TaskChoices.FirstOrDefault(c => c.TaskId == task.Id) is { } choice)
        {
            SelectedTaskChoice = choice;
            TaskText = choice.Display;
        }

        FocusInputRequested?.Invoke(this, EventArgs.Empty);
    }

    private DateOnly LocalToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone).Date);

    private static Window? Owner => Application.Current.MainWindow;
}

/// <summary>Writing to the clipboard, which another program may hold open for a moment.</summary>
public static class ClipboardText
{
    public static bool TrySet(string text)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Thread.Sleep(50);
            }
        }

        return false;
    }
}
