using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;

namespace UnruhTime.App.ViewModels;

public sealed record PickerItem(string Title, string Detail, PickerTask? Task, bool IsCreate, bool IsRunning);

/// <summary>The task picker box (default hotkey Ctrl+Alt+G): search and start a task, or create a new one.</summary>
public sealed partial class PickerViewModel : ObservableObject
{
    private const int MaxItems = 12;

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private readonly IReadOnlyList<PickerTask> _tasks;
    private readonly Phase _defaultPhase;
    private readonly IReadOnlyList<TaskItem> _closedInDefaultPhase;
    private readonly long? _runningTaskId;
    private readonly string? _runningTaskName;

    public PickerViewModel(UnruhApp app, ChangeNotifier notifier)
    {
        _app = app;
        _notifier = notifier;
        _tasks = app.Tasks.ListForPicker();
        _defaultPhase = app.Phases.GetDefault();
        _closedInDefaultPhase = app.Tasks.List(_defaultPhase.Id, includeArchived: true).Where(t => t.State != TaskState.Open).ToList();
        var running = app.Tracking.GetRunning();
        _runningTaskId = running?.Task.Id;
        _runningTaskName = running?.Task.Name;
        RunningText = running is null ? "Not tracking" : $"Tracking: {running.Task.Name}";
        Update();
    }

    public ObservableCollection<PickerItem> Items { get; } = [];

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial PickerItem? SelectedItem { get; set; }

    /// <summary>Feedback below the list: parsed start time, estimate, or an error.</summary>
    [ObservableProperty]
    public partial string Hint { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HintIsError { get; private set; }

    public string RunningText { get; }

    partial void OnTextChanged(string value) => Update();

    partial void OnSelectedItemChanged(PickerItem? value)
    {
        if (LogText is null)
        {
            UpdateHint(Parse());
        }
    }

    /// <summary>Starts or creates the selected item. Returns true if the picker should close.</summary>
    public bool Execute(bool startNow)
    {
        if (LogText is { } logText)
        {
            return AddLogEntry(logText);
        }

        var input = Parse();
        if (input.Error is not null)
        {
            ShowHint(input.Error, error: true);
            return false;
        }

        var item = SelectedItem;
        if (item is null)
        {
            return false;
        }

        try
        {
            if (item.IsCreate)
            {
                // Creates the task (or reopens a done one) in the same transaction as the start, so a
                // failed start leaves nothing behind.
                var task = TaskRef.ByName(input.Query, input.Planned);
                if (startNow)
                {
                    _app.Tracking.Start(task, input.At);
                }
                else
                {
                    _app.Tasks.Ensure(task);
                }
            }
            else if (item.Task is { } pick)
            {
                _app.Tracking.Start(pick.Task.Id, input.At);
            }
        }
        catch (UnruhException ex)
        {
            ShowHint(ex.Message, error: true);
            return false;
        }

        _notifier.Notify();
        return true;
    }

    /// <summary>"+ text" writes a log entry for the running task instead of switching.</summary>
    private string? LogText => Text.TrimStart().StartsWith('+') ? Text.TrimStart()[1..].Trim() : null;

    private bool AddLogEntry(string text)
    {
        try
        {
            _app.Log.AddToRunning(text);
        }
        catch (UnruhException ex)
        {
            ShowHint(ex.Message, error: true);
            return false;
        }

        _notifier.Notify();
        return true;
    }

    public void MoveSelection(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        var index = SelectedItem is null ? -1 : Items.IndexOf(SelectedItem);
        SelectedItem = Items[Math.Clamp(index + delta, 0, Items.Count - 1)];
    }

    private PickerInput Parse() => PickerInput.Parse(Text, _app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone);

    private void Update()
    {
        if (LogText is { } logText)
        {
            Items.Clear();
            SelectedItem = null;
            if (_runningTaskName is null)
            {
                ShowHint("Nothing is being tracked: a log entry needs a running task (or use \"Log entry…\" in the tray menu).", error: true);
            }
            else
            {
                ShowHint(logText.Length == 0
                    ? $"Log entry for “{_runningTaskName}”: type what you did, Enter adds it."
                    : $"Enter adds this to the log of “{_runningTaskName}”.", error: false);
            }

            return;
        }

        var input = Parse();
        var query = input.Query;

        var matches = _tasks
            .Select(t => (Task: t, Score: TaskMatcher.Score(t.Task.Name, query)))
            .Where(x => x.Score is not null)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Task.Phase.IsDefault)
            .ThenByDescending(x => x.Task.LastUsed)
            .Take(MaxItems)
            .ToList();

        var items = matches.Select(x => ToItem(x.Task)).ToList();

        // Offer "Create" unless the default phase already has an open task with exactly this name; a
        // done or archived one of that name is offered as "Reopen".
        var name = query.Trim();
        var exists = _tasks.Any(t => t.Phase.Id == _defaultPhase.Id && string.Equals(t.Task.Name, name, StringComparison.OrdinalIgnoreCase));
        if (name.Length > 0 && !exists)
        {
            var planned = input.Planned is { } p ? $" · planned {Duration.FormatHmLabel(p)}" : string.Empty;
            var closed = _closedInDefaultPhase.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            var create = closed is null
                ? new PickerItem($"Create “{name}”", $"new task in {_defaultPhase.Name}{planned}", null, IsCreate: true, IsRunning: false)
                : new PickerItem($"Reopen “{closed.Name}”", $"{closed.State.ToString().ToLowerInvariant()} task in {_defaultPhase.Name}{planned}", null, IsCreate: true, IsRunning: false);

            // Weak (fuzzy-only) matches must not win over creating what was typed.
            var strongMatch = matches.Count > 0 && matches[0].Score >= TaskMatcher.Contains;
            items.Insert(strongMatch ? items.Count : 0, create);
        }

        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        SelectedItem = Items.FirstOrDefault();
        UpdateHint(input);
    }

    private PickerItem ToItem(PickerTask t)
    {
        var parts = new List<string>();
        if (t.Task.Id == _runningTaskId)
        {
            parts.Add("running");
        }

        if (!t.Phase.IsDefault)
        {
            parts.Add(t.Phase.Name);
        }

        if (t.Task.Planned is { } p)
        {
            parts.Add($"planned {Duration.FormatHmLabel(p)}");
        }

        return new PickerItem(t.Task.Name, string.Join(" · ", parts), t, IsCreate: false, IsRunning: t.Task.Id == _runningTaskId);
    }

    private void UpdateHint(PickerInput input)
    {
        if (input.Error is not null)
        {
            ShowHint(input.Error, error: true);
            return;
        }

        if (input.At is { } at)
        {
            var local = TimeZoneInfo.ConvertTime(at, _app.Clock.LocalTimeZone);
            var cut = _runningTaskId is null ? string.Empty : " — the running task is stopped at that time";
            ShowHint($"Starts at {local:HH:mm}{cut}.", error: false);
            return;
        }

        ShowHint("Enter start  ·  Shift+Enter create without starting  ·  ~2h estimate  ·  @10:30 started at  ·  +text log entry  ·  Esc close", error: false);
    }

    private void ShowHint(string text, bool error)
    {
        Hint = text;
        HintIsError = error;
    }
}
