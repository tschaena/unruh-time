using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.Views;

namespace UnruhTime.App.ViewModels;

/// <summary>The views of the report tab.</summary>
public enum ReportMode { Phase, Day, Tag }

public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>How often the data is re-read, to pick up changes made by the CLI.</summary>
    private const int ReloadEverySeconds = 5;

    /// <summary>Setting: list closed phases in the phase selector of the Tasks tab.</summary>
    public const string ShowClosedPhasesKey = "ui.showClosedPhases";

    /// <summary>Setting: the time slices panel beside the task list is open.</summary>
    private const string SlicesPanelOpenKey = "ui.slicesPanelOpen";

    /// <summary>Setting: width of the time slices panel in device-independent pixels.</summary>
    private const string SlicesPanelWidthKey = "ui.slicesPanelWidth";

    /// <summary>Width of the time slices panel until the user drags the splitter.</summary>
    public const double DefaultSlicesPanelWidth = 420;

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private readonly DispatcherTimer _timer;
    private RunningSlice? _running;
    private DateTimeOffset _loadedAt;
    private TimeSpan _runningActualAtLoad;
    private int _ticks;
    private bool _updatingPhases;

    public MainViewModel(UnruhApp app, ChangeNotifier notifier)
    {
        _app = app;
        _notifier = notifier;
        DayView = SlicesViewModel.ForDay(app, notifier, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(app.Clock.GetUtcNow(), app.Clock.LocalTimeZone).Date));
        TaskSlices = SlicesViewModel.ForTask(app, notifier, null);
        Report = new ReportViewModel(app, notifier);
        Tags = new TagsViewModel(app, notifier);
        DayReport = new DayReportViewModel(app, notifier, Report, DayView.Day);
        Log = new LogViewModel(app, notifier);
        DayView.AttachLog(Log);
        DayView.GoToTaskRequested += (_, task) => ShowTaskInList(task.Id);
        _notifier.Changed += (_, _) => Reload();
        TasksView = CollectionViewSource.GetDefaultView(Tasks);
        TasksView.Filter = FilterTask;
        ShowClosedPhases = app.Settings.GetBool(ShowClosedPhasesKey, false);
        IsSlicesPanelOpen = app.Settings.GetBool(SlicesPanelOpenKey, false);

        Reload();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher);
        _timer.Start();
    }

    public ObservableCollection<PhaseItem> Phases { get; } = [];

    public ObservableCollection<TaskRow> Tasks { get; } = [];

    public ICollectionView TasksView { get; }

    /// <summary>Raised when the user wants to show or hide the mini window.</summary>
    public event EventHandler? ToggleMiniRequested;

    /// <summary>The day tab.</summary>
    public SlicesViewModel DayView { get; }

    /// <summary>The time slices panel beside the task list (follows the selected task).</summary>
    public SlicesViewModel TaskSlices { get; }

    /// <summary>The time slices panel to the right of the task list is shown.</summary>
    [ObservableProperty]
    public partial bool IsSlicesPanelOpen { get; set; }

    partial void OnIsSlicesPanelOpenChanged(bool value) => _app.Settings.SetBool(SlicesPanelOpenKey, value);

    /// <summary>The remembered width of the time slices panel.</summary>
    public double SlicesPanelWidth
    {
        get => _app.Settings.GetDouble(SlicesPanelWidthKey) is { } w and > 0 ? w : DefaultSlicesPanelWidth;
        set => _app.Settings.SetDouble(SlicesPanelWidthKey, value);
    }

    /// <summary>Opens or closes the time slices panel (Ctrl+T).</summary>
    [RelayCommand]
    private void ToggleSlicesPanel()
    {
        SelectedTab = 0;
        IsSlicesPanelOpen = !IsSlicesPanelOpen;
    }

    /// <summary>The report tab.</summary>
    public ReportViewModel Report { get; }

    /// <summary>The report of one day (report tab, by day).</summary>
    public DayReportViewModel DayReport { get; }

    /// <summary>The tags tab.</summary>
    public TagsViewModel Tags { get; }

    /// <summary>The log book (input line and Markdown of the day tab).</summary>
    public LogViewModel Log { get; }

    /// <summary>0 = tasks, 1 = day, 2 = report (by phase, day or tag).</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    /// <summary>What the report tab shows: the report of a phase, of a day, or the time per tag.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReportByPhase), nameof(ReportByDay), nameof(ReportByTag))]
    public partial ReportMode ReportMode { get; set; }

    // one property per radio button; unchecking is ignored, the newly checked button sets the mode
    public bool ReportByPhase
    {
        get => ReportMode == ReportMode.Phase;
        set => SelectReportMode(ReportMode.Phase, value);
    }

    public bool ReportByDay
    {
        get => ReportMode == ReportMode.Day;
        set => SelectReportMode(ReportMode.Day, value);
    }

    public bool ReportByTag
    {
        get => ReportMode == ReportMode.Tag;
        set => SelectReportMode(ReportMode.Tag, value);
    }

    private void SelectReportMode(ReportMode mode, bool selected)
    {
        if (selected)
        {
            ReportMode = mode;
        }
    }

    partial void OnReportModeChanged(ReportMode value) => UpdateReportVisibility();

    private void UpdateReportVisibility() => DayReport.IsVisible = SelectedTab == 2 && ReportByDay;

    partial void OnSelectedTabChanged(int value)
    {
        Report.IsVisible = value == 2;
        if (value == 2)
        {
            DayReport.Day = DayView.Day; // the day report opens on the day of the Journal tab
        }

        UpdateReportVisibility();
        if (value == 2 && SelectedPhase is not null)
        {
            Report.ShowPhase(SelectedPhase.Id); // the report opens on the phase of the Tasks tab
            Report.Reload();
        }
    }

    public string DatabasePath => _app.Database.Path;

    [ObservableProperty]
    public partial PhaseItem? SelectedPhase { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartStopCommand), nameof(EditTaskCommand), nameof(ToggleDoneCommand), nameof(DeleteTaskCommand), nameof(ShowSlicesCommand), nameof(MoveToPhaseCommand), nameof(MergeIntoCommand), nameof(AddLogEntryCommand))]
    public partial TaskRow? SelectedTask { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowDone { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string RunningText { get; private set; } = "Not tracking";

    [ObservableProperty]
    public partial string RunningElapsed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalsText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SetDefaultPhaseCommand), nameof(ClosePhaseCommand), nameof(DeletePhaseCommand))]
    public partial bool SelectedPhaseIsDefault { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClosePhaseCommand), nameof(ReopenPhaseCommand))]
    public partial bool SelectedPhaseIsClosed { get; private set; }

    /// <summary>Closed phases are hidden from the phase selector unless this is on (the Report tab lists them always).</summary>
    [ObservableProperty]
    public partial bool ShowClosedPhases { get; set; }

    partial void OnShowClosedPhasesChanged(bool value)
    {
        _app.Settings.SetBool(ShowClosedPhasesKey, value);
        LoadPhases();
        LoadTasks();
    }

    // ---- loading -------------------------------------------------------------------------

    /// <summary>Re-reads phases, tasks and the running slice, keeping the selection.</summary>
    public void Reload()
    {
        LoadPhases();
        LoadTasks();
        Log?.Reload();
    }

    private void LoadPhases()
    {
        var phases = _app.Phases.List(includeClosed: ShowClosedPhases);
        var selectedId = SelectedPhase?.Id;

        var changed = phases.Count != Phases.Count || phases.Where((p, i) => Phases[i].Phase != p).Any();
        if (changed)
        {
            _updatingPhases = true;
            try
            {
                Phases.Clear();
                foreach (var p in phases)
                {
                    Phases.Add(new PhaseItem(p));
                }
            }
            finally
            {
                _updatingPhases = false;
            }
        }

        var selected = Phases.FirstOrDefault(p => p.Id == selectedId) ?? Phases.FirstOrDefault(p => p.Phase.IsDefault) ?? Phases.FirstOrDefault();
        if (!ReferenceEquals(selected, SelectedPhase))
        {
            _updatingPhases = true;
            try
            {
                SelectedPhase = selected;
            }
            finally
            {
                _updatingPhases = false;
            }
        }

        SelectedPhaseIsDefault = SelectedPhase?.Phase.IsDefault == true;
        SelectedPhaseIsClosed = SelectedPhase?.Phase.State == PhaseState.Closed;
    }

    private void LoadTasks()
    {
        _running = _app.Tracking.GetRunning();
        _loadedAt = _app.Clock.GetUtcNow();

        if (SelectedPhase is null)
        {
            Tasks.Clear();
            UpdateRunning();
            return;
        }

        var report = _app.Reports.ForPhase(SelectedPhase.Id);
        var tagsByTask = _app.Tags.TagsByTask();
        var selectedId = SelectedTask?.Id;

        // Merge into the existing rows so selection and scroll position survive a reload.
        var byId = Tasks.ToDictionary(r => r.Id);
        var wanted = report.Rows.Select(r => r.Task.Id).ToHashSet();
        for (var i = Tasks.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Tasks[i].Id))
            {
                Tasks.RemoveAt(i);
            }
        }

        for (var i = 0; i < report.Rows.Count; i++)
        {
            var row = report.Rows[i];
            var running = _running?.Task.Id == row.Task.Id;
            var tagsText = tagsByTask.TryGetValue(row.Task.Id, out var rowTags) ? string.Join(' ', rowTags.Select(g => "#" + g.Name)) : string.Empty;
            if (byId.TryGetValue(row.Task.Id, out var existing))
            {
                existing.Update(row.Task, row.Actual, running, tagsText);
                var index = Tasks.IndexOf(existing);
                if (index != i)
                {
                    Tasks.Move(index, i);
                }
            }
            else
            {
                Tasks.Insert(i, new TaskRow(row.Task, row.Actual, running, tagsText));
            }

            if (running)
            {
                _runningActualAtLoad = row.Actual;
            }
        }

        TasksView.Refresh();
        SelectedTask = Tasks.FirstOrDefault(r => r.Id == selectedId);
        UpdateRunning();
        UpdateTotals();
    }

    private void Tick()
    {
        if (++_ticks % ReloadEverySeconds == 0)
        {
            Reload();
        }
        else
        {
            UpdateRunning();
        }
    }

    /// <summary>Updates the running indicator and the live actual time of the running row.</summary>
    private void UpdateRunning()
    {
        IsRunning = _running is not null;
        if (_running is null)
        {
            RunningText = "Not tracking";
            RunningElapsed = string.Empty;
            return;
        }

        var now = _app.Clock.GetUtcNow();
        RunningText = SelectedPhase?.Id == _running.Phase.Id
            ? _running.Task.Name
            : $"{_running.Task.Name}  ·  {_running.Phase.Name}";
        RunningElapsed = Duration.FormatHms(now - _running.Slice.Start);

        if (Tasks.FirstOrDefault(r => r.IsRunning) is { } row)
        {
            row.SetActual(_runningActualAtLoad + (now - _loadedAt));
            UpdateTotals();
        }
    }

    private void UpdateTotals()
    {
        var planned = Tasks.Aggregate(TimeSpan.Zero, (sum, r) => sum + (r.Task.Planned ?? TimeSpan.Zero));
        var actual = Tasks.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Actual);
        var diff = actual - planned;
        var sign = diff > TimeSpan.Zero ? "+" : string.Empty;
        TotalsText = $"{Tasks.Count} tasks   ·   planned {Duration.FormatHmLabel(planned)}   ·   actual {Duration.FormatHmLabel(actual)}   ·   difference {sign}{Duration.FormatHmLabel(diff)}";
    }

    private bool FilterTask(object item)
    {
        if (item is not TaskRow row)
        {
            return false;
        }

        if (!ShowDone && row.IsDone)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(SearchText)
               || row.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)
               || row.Description?.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase) == true
               || row.TagsText.Contains(SearchText.Trim().TrimStart('#'), StringComparison.OrdinalIgnoreCase);
    }

    partial void OnSelectedPhaseChanged(PhaseItem? value)
    {
        if (_updatingPhases)
        {
            return;
        }

        SelectedPhaseIsDefault = value?.Phase.IsDefault == true;
        SelectedPhaseIsClosed = value?.Phase.State == PhaseState.Closed;
        SelectedTask = null;
        Tasks.Clear();
        LoadTasks();
    }

    partial void OnSearchTextChanged(string value) => TasksView.Refresh();

    partial void OnShowDoneChanged(bool value) => TasksView.Refresh();

    // ---- commands ------------------------------------------------------------------------

    private bool HasTask(TaskRow? row) => (row ?? SelectedTask) is not null;

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void StartStop(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        Run(() =>
        {
            if (row.IsRunning)
            {
                _app.Tracking.Stop();
            }
            else
            {
                _app.Tracking.Start(row.Id);
            }
        });
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => Run(() => _app.Tracking.Stop());

    [RelayCommand]
    private void NewTask()
    {
        if (SelectedPhase is null)
        {
            return;
        }

        var phase = SelectedPhase.Phase;
        var result = TaskDialog.Show(Owner, $"New task in '{phase.Name}'", task: null, [], _app.Tags.List());
        if (result is null)
        {
            return;
        }

        // Names are unique within a phase: offer the task that already has the name instead of an error.
        var existing = _app.Tasks.FindExact(phase.Id, result.Name);
        if (existing is not null && !ConfirmUseExisting(existing, phase))
        {
            return;
        }

        Run(() =>
        {
            var task = existing is null
                ? _app.Tasks.Add(phase.Id, result.Name, result.Planned, result.Description)
                : existing.State == TaskState.Open && result.JournalLink is null
                    ? existing
                    : _app.Tasks.Update(existing with
                    {
                        State = TaskState.Open,
                        Planned = result.Planned ?? existing.Planned,
                        Description = result.Description ?? existing.Description,
                        JournalLink = result.JournalLink ?? existing.JournalLink,
                    });
            if (result.JournalLink is not null && existing is null)
            {
                task = _app.Tasks.Update(task with { JournalLink = result.JournalLink });
            }

            if (result.Tags.Count > 0 || existing is null)
            {
                // an existing task keeps its tags; the new ones are added
                var keep = existing is null ? [] : _app.Tags.TagsOf(task.Id).Select(t => t.Name);
                _app.Tags.SetTags(task.Id, keep.Concat(result.Tags));
            }

            if (result.StartNow)
            {
                _app.Tracking.Start(task.Id);
            }

            SelectAfterReload(task.Id);
        });
    }

    private bool ConfirmUseExisting(TaskItem existing, Phase phase)
    {
        var (question, title) = existing.State switch
        {
            TaskState.Open => ($"'{phase.Name}' already has a task named '{existing.Name}'.\n\nUse that task?", "Task exists"),
            var state => ($"'{phase.Name}' already has a task named '{existing.Name}' ({(state == TaskState.Done ? "done" : "archived")}).\n\n"
                + "Reopen it? Its tracked time is kept and new time is added to it. To track separately, choose a different name.",
                "Reopen task"),
        };

        return MessageBox.Show(Owner!, question, title, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK)
            == MessageBoxResult.OK;
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void EditTask(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        var result = TaskDialog.Show(Owner, "Edit task", row.Task, _app.Tags.TagsOf(row.Task.Id), _app.Tags.List());
        if (result is null)
        {
            return;
        }

        Run(() =>
        {
            _app.Tasks.Update(row.Task with
            {
                Name = result.Name,
                Planned = result.Planned,
                Description = result.Description,
                State = result.State,
                JournalLink = result.JournalLink,
            });
            _app.Tags.SetTags(row.Task.Id, result.Tags);
        });
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void ToggleDone(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        Run(() =>
        {
            if (!row.IsDone && row.IsRunning)
            {
                _app.Tracking.Stop();
            }

            _app.Tasks.Update(row.Task with { State = row.IsDone ? TaskState.Open : TaskState.Done });
        });
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void DeleteTask(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        var tracked = row.Actual > TimeSpan.Zero
            ? $"\n\nThis also deletes {Duration.FormatHmLabel(row.Actual)} of tracked time."
            : string.Empty;
        var answer = MessageBox.Show(
            Owner,
            $"Delete the task '{row.Name}'?{tracked}",
            "Delete task",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            Run(() => _app.Tasks.Delete(row.Id));
        }
    }

    [RelayCommand]
    private void NewPhase()
    {
        var result = PhaseDialog.Show(Owner);
        if (result is null)
        {
            return;
        }

        Run(() =>
        {
            var phase = _app.Phases.Create(result.Value.Name, result.Value.MakeDefault);
            Reload();
            SelectedPhase = Phases.FirstOrDefault(p => p.Id == phase.Id);
        });
    }

    /// <summary>Imports a task list from the clipboard (with a preview) and shows the phase it went into.</summary>
    [RelayCommand]
    private void ImportTasks() => ImportTasksFrom(null);

    /// <summary>Imports a task list from a file, or from the clipboard if <paramref name="filePath"/> is null.</summary>
    public void ImportTasksFrom(string? filePath)
    {
        if (ImportDialog.Show(_app, Owner, filePath) is not { } phaseName)
        {
            return;
        }

        _notifier.Notify();
        SelectedTab = 0;
        SelectedPhase = Phases.FirstOrDefault(p => p.Phase.Name == phaseName) ?? SelectedPhase;
    }

    private bool CanSetDefaultPhase() => SelectedPhase is not null && !SelectedPhaseIsDefault;

    [RelayCommand(CanExecute = nameof(CanSetDefaultPhase))]
    private void SetDefaultPhase()
    {
        if (SelectedPhase is { } phase)
        {
            Run(() => _app.Phases.SetDefault(phase.Phase.Name));
        }
    }

    [RelayCommand]
    private void RenamePhase()
    {
        if (SelectedPhase is not { } item || PhaseDialog.ShowRename(Owner, item.Phase.Name) is not { } name)
        {
            return;
        }

        Run(() => _app.Phases.Rename(item.Phase.Name, name));
    }

    private bool CanClosePhase() => SelectedPhase is not null && !SelectedPhaseIsDefault && !SelectedPhaseIsClosed;

    /// <summary>Closes (archives) the phase: hidden from the pickers and, unless shown, from the phase selector; the report stays.</summary>
    [RelayCommand(CanExecute = nameof(CanClosePhase))]
    private void ClosePhase()
    {
        if (SelectedPhase is not { } item)
        {
            return;
        }

        var running = _app.Tracking.GetRunning();
        var note = running?.Task.PhaseId == item.Id
            ? $"\n\n'{running.Task.Name}' of this phase is running; it keeps running until you stop it."
            : string.Empty;
        var answer = MessageBox.Show(
            Owner!,
            $"Close the phase '{item.Phase.Name}'?\n\nIts tasks no longer appear in the task picker. The report stays available, "
                + $"and you can reopen the phase at any time (phase menu, \"Show closed phases\").{note}",
            "Close phase",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question,
            MessageBoxResult.OK);
        if (answer == MessageBoxResult.OK)
        {
            Run(() => _app.Phases.Close(item.Phase.Name));
        }
    }

    private bool CanDeletePhase() => SelectedPhase is not null && !SelectedPhaseIsDefault;

    /// <summary>Deletes the phase with all its tasks and time slices, after a confirmation that says what is lost.</summary>
    [RelayCommand(CanExecute = nameof(CanDeletePhase))]
    private void DeletePhase()
    {
        if (SelectedPhase is not { } item)
        {
            return;
        }

        PhaseContents contents;
        try
        {
            contents = _app.Phases.Contents(item.Phase.Name);
        }
        catch (UnruhException ex)
        {
            MessageBox.Show(Owner!, ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var what = contents.TaskCount == 0
            ? "The phase has no tasks."
            : $"This also deletes its {contents.TaskCount} task{(contents.TaskCount == 1 ? "" : "s")}"
                + (contents.Tracked > TimeSpan.Zero ? $" and {Duration.FormatHmLabel(contents.Tracked)} of tracked time." : ".");
        var running = contents.HasRunning ? "\n\nA task of this phase is running; tracking stops." : string.Empty;
        var keep = item.Phase.State == PhaseState.Closed
            ? string.Empty
            : "\n\nTo keep the time for reports, close the phase instead.";
        var answer = MessageBox.Show(
            Owner!,
            $"Delete the phase '{item.Phase.Name}'?\n\n{what}{running}{keep}\n\nThis cannot be undone.",
            "Delete phase",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            Run(() => _app.Phases.Delete(item.Phase.Name));
        }
    }

    private bool CanReopenPhase() => SelectedPhase is not null && SelectedPhaseIsClosed;

    [RelayCommand(CanExecute = nameof(CanReopenPhase))]
    private void ReopenPhase()
    {
        if (SelectedPhase is { } item)
        {
            Run(() => _app.Phases.Reopen(item.Phase.Name));
        }
    }

    [RelayCommand]
    private void Refresh() => Reload();

    [RelayCommand]
    private void ToggleMini() => ToggleMiniRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when the user wants to open the settings.</summary>
    public event EventHandler? SettingsRequested;

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    public void ShowDayView()
    {
        DayView.TodayCommand.Execute(null);
        SelectedTab = 1;
    }

    /// <summary>Tab 3 (Ctrl+4) is the tag view of the report tab.</summary>
    [RelayCommand]
    private void SelectTab(string index)
    {
        var tab = int.Parse(index);
        if (tab == 3)
        {
            ReportByTag = true;
            tab = 2;
        }

        SelectedTab = tab;
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void ShowSlices(TaskRow? row)
    {
        if ((row ?? SelectedTask) is { } r)
        {
            ShowSlicesOf(r.Task);
        }
    }

    /// <summary>Raised after a task was selected by <see cref="ShowTaskInList"/>; the window scrolls it into view.</summary>
    public event EventHandler<TaskRow>? TaskRevealed;

    /// <summary>
    /// Switches to the Tasks tab with the task selected: in its phase, even if that is closed, with
    /// done tasks shown and a search that would hide it cleared.
    /// </summary>
    public void ShowTaskInList(long taskId)
    {
        TaskItem task;
        try
        {
            task = _app.Tasks.Get(taskId);
        }
        catch (UnruhException)
        {
            return; // deleted in the meantime
        }

        var phase = _app.Phases.List(includeClosed: true).FirstOrDefault(p => p.Id == task.PhaseId);
        if (phase is null)
        {
            return;
        }

        if (phase.State == PhaseState.Closed && !ShowClosedPhases)
        {
            ShowClosedPhases = true;
        }

        SelectedTab = 0;
        if (SelectedPhase?.Id != phase.Id)
        {
            SelectedPhase = Phases.FirstOrDefault(p => p.Id == phase.Id);
        }

        if (task.State != TaskState.Open)
        {
            ShowDone = true;
        }

        var row = Tasks.FirstOrDefault(r => r.Id == taskId);
        if (row is not null && !FilterTask(row))
        {
            SearchText = string.Empty;
        }

        SelectedTask = row;
        if (row is not null)
        {
            TaskRevealed?.Invoke(this, row);
        }
    }

    /// <summary>Opens the time slices panel beside the task list for a task.</summary>
    public void ShowSlicesOf(TaskItem task)
    {
        TaskSlices.ShowTask(task);
        SelectedTab = 0;
        IsSlicesPanelOpen = true;
    }

    partial void OnSelectedTaskChanged(TaskRow? value)
    {
        if (value is not null)
        {
            TaskSlices?.ShowTask(value.Task);
        }
    }

    /// <summary>Opens the day tab with the log input line ready for a new entry (Ctrl+L).</summary>
    [RelayCommand]
    public void StartLogEntry() => ShowLogFor(null);

    /// <summary>Shows the day tab (today) with the log input line focused, for a task or the running one.</summary>
    public void ShowLogFor(TaskItem? task)
    {
        SelectedTab = 1;
        Log.StartEntry(task);
    }

    /// <summary>Adds a log entry for the selected task, with any date and time (task context menu).</summary>
    [RelayCommand(CanExecute = nameof(HasTask))]
    private void AddLogEntry(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is not null && LogEntryDialog.ShowAdd(_app, Owner, row.Task))
        {
            _notifier.Notify();
        }
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void MoveToPhase(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        var phases = _app.Phases.List(includeClosed: false).Where(p => p.Id != row.Task.PhaseId).ToList();
        if (phases.Count == 0)
        {
            MessageBox.Show(Owner!, "There is no other phase. Create one with \"New phase…\" first.", "Move task", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var target = ChooserDialog.ChoosePhase(Owner, "Move task", $"Move '{row.Name}' with all its time slices to phase:", phases);
        if (target is not null)
        {
            Run(() => _app.Tasks.MoveToPhase(row.Id, target.Id));
        }
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void MergeInto(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        var choices = TaskChoices.Load(_app, exclude: row.Id);
        var targetId = ChooserDialog.ChooseTask(
            Owner,
            "Merge task",
            $"Merge '{row.Name}' into task (its time slices move there, planned times are added, '{row.Name}' is deleted):",
            choices,
            _app,
            allowCreate: false,
            okText: "Merge");
        if (targetId?.Id is { } id) // allowCreate: false, so always an existing task
        {
            Run(() => _app.Tasks.Merge(row.Id, id));
        }
    }

    // ---- helpers -------------------------------------------------------------------------

    private static Window? Owner => Application.Current.MainWindow;

    private long? _selectAfterReload;

    private void SelectAfterReload(long taskId) => _selectAfterReload = taskId;

    /// <summary>Runs a change, shows rule violations as a message, and reloads.</summary>
    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (UnruhException ex)
        {
            MessageBox.Show(Owner!, ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _notifier.Notify(); // reloads this view model and the mini window
        if (_selectAfterReload is { } id)
        {
            _selectAfterReload = null;
            SelectedTask = Tasks.FirstOrDefault(r => r.Id == id);
        }
    }
}
