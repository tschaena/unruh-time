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

public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>How often the data is re-read, to pick up changes made by the CLI.</summary>
    private const int ReloadEverySeconds = 5;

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
        _notifier.Changed += (_, _) => Reload();
        TasksView = CollectionViewSource.GetDefaultView(Tasks);
        TasksView.Filter = FilterTask;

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

    /// <summary>The time slices tab (follows the selected task).</summary>
    public SlicesViewModel TaskSlices { get; }

    /// <summary>The report tab.</summary>
    public ReportViewModel Report { get; }

    /// <summary>0 = tasks, 1 = day, 2 = time slices, 3 = report.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    partial void OnSelectedTabChanged(int value)
    {
        Report.IsVisible = value == 3;
        if (value == 3 && SelectedPhase is not null)
        {
            Report.ShowPhase(SelectedPhase.Id); // the report opens on the phase of the Tasks tab
            Report.Reload();
        }
    }

    public string DatabasePath => _app.Database.Path;

    [ObservableProperty]
    public partial PhaseItem? SelectedPhase { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartStopCommand), nameof(EditTaskCommand), nameof(ToggleDoneCommand), nameof(DeleteTaskCommand), nameof(ShowSlicesCommand), nameof(MoveToPhaseCommand), nameof(MergeIntoCommand))]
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
    [NotifyCanExecuteChangedFor(nameof(SetDefaultPhaseCommand))]
    public partial bool SelectedPhaseIsDefault { get; private set; }

    // ---- loading -------------------------------------------------------------------------

    /// <summary>Re-reads phases, tasks and the running slice, keeping the selection.</summary>
    public void Reload()
    {
        LoadPhases();
        LoadTasks();
    }

    private void LoadPhases()
    {
        var phases = _app.Phases.List();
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
            if (byId.TryGetValue(row.Task.Id, out var existing))
            {
                existing.Update(row.Task, row.Actual, running);
                var index = Tasks.IndexOf(existing);
                if (index != i)
                {
                    Tasks.Move(index, i);
                }
            }
            else
            {
                Tasks.Insert(i, new TaskRow(row.Task, row.Actual, running));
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
        TotalsText = $"{Tasks.Count} tasks   ·   planned {Duration.FormatHms(planned)}   ·   actual {Duration.FormatHms(actual)}   ·   difference {sign}{Duration.FormatHms(diff)}";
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
               || row.Description?.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase) == true;
    }

    partial void OnSelectedPhaseChanged(PhaseItem? value)
    {
        if (_updatingPhases)
        {
            return;
        }

        SelectedPhaseIsDefault = value?.Phase.IsDefault == true;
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
        var result = TaskDialog.Show(Owner, $"New task in '{phase.Name}'", task: null);
        if (result is null)
        {
            return;
        }

        Run(() =>
        {
            var task = _app.Tasks.Add(phase.Id, result.Name, result.Planned, result.Description);
            if (result.StartNow)
            {
                _app.Tracking.Start(task.Id);
            }

            SelectAfterReload(task.Id);
        });
    }

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void EditTask(TaskRow? row)
    {
        row ??= SelectedTask;
        if (row is null)
        {
            return;
        }

        var result = TaskDialog.Show(Owner, "Edit task", row.Task);
        if (result is null)
        {
            return;
        }

        Run(() => _app.Tasks.Update(row.Task with
        {
            Name = result.Name,
            Planned = result.Planned,
            Description = result.Description,
            State = result.State,
        }));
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
            ? $"\n\nThis also deletes {Duration.FormatHms(row.Actual)} of tracked time."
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

    [RelayCommand]
    private void SelectTab(string index) => SelectedTab = int.Parse(index);

    [RelayCommand(CanExecute = nameof(HasTask))]
    private void ShowSlices(TaskRow? row)
    {
        if ((row ?? SelectedTask) is { } r)
        {
            ShowSlicesOf(r.Task);
        }
    }

    /// <summary>Opens the time slices tab for a task.</summary>
    public void ShowSlicesOf(TaskItem task)
    {
        TaskSlices.ShowTask(task);
        SelectedTab = 2;
    }

    partial void OnSelectedTaskChanged(TaskRow? value)
    {
        if (value is not null)
        {
            TaskSlices?.ShowTask(value.Task);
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

        var phases = _app.Phases.List().Where(p => p.Id != row.Task.PhaseId).ToList();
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
