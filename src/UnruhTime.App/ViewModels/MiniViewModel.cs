using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;

namespace UnruhTime.App.ViewModels;

/// <summary>
/// State shown by the mini window and the tray icon: the running task, the current slice's elapsed
/// time and today's total for that task.
/// </summary>
public sealed partial class MiniViewModel : ObservableObject
{
    private const int ReloadEverySeconds = 5;

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private readonly Action _openPicker;
    private readonly Action _openMain;
    private readonly Func<string> _hotkeyText;
    private readonly Action _openDayView;
    private readonly Action _openLogEntry;
    private readonly Action<long> _editTask;
    private readonly DispatcherTimer _timer;
    private RunningSlice? _running;
    private RunningSlice? _last;
    private TimeSpan _todayAtLoad;
    private DateTimeOffset _loadedAt;
    private int _ticks;

    public MiniViewModel(UnruhApp app, ChangeNotifier notifier, Action openPicker, Action openMain, Func<string> hotkeyText, Action openDayView, Action openLogEntry, Action<long> editTask)
    {
        _editTask = editTask;
        _openLogEntry = openLogEntry;
        _openDayView = openDayView;
        _hotkeyText = hotkeyText;
        _app = app;
        _notifier = notifier;
        _openPicker = openPicker;
        _openMain = openMain;
        _notifier.Changed += (_, _) => Reload();
        Reload();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher);
        _timer.Start();
    }

    /// <summary>Raised every second after the display values were updated (used for the tray tooltip).</summary>
    public event EventHandler? Updated;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartStopCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditTaskCommand))]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string TaskName { get; private set; } = "Not tracking";

    [ObservableProperty]
    public partial string Elapsed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Detail { get; private set; } = string.Empty;

    /// <summary>Today's total for the running task, shown below the elapsed time.</summary>
    [ObservableProperty]
    public partial string Today { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartStopCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditTaskCommand))]
    public partial bool CanResume { get; private set; }

    /// <summary>The current task picker hotkey, e.g. "Ctrl+Alt+G".</summary>
    [ObservableProperty]
    public partial string HotkeyText { get; private set; } = string.Empty;

    public string Tooltip => _running is null
        ? "Unruh Time — not tracking"
        : $"Unruh Time — {TaskName} ({Elapsed})";

    public void Reload()
    {
        HotkeyText = _hotkeyText();
        _running = _app.Tracking.GetRunning();
        _last = _running ?? _app.Tracking.GetLast();
        _loadedAt = _app.Clock.GetUtcNow();
        _todayAtLoad = _running is null ? TimeSpan.Zero : _app.Tracking.TodayForTask(_running.Task.Id);
        Refresh();
    }

    private void Tick()
    {
        if (++_ticks % ReloadEverySeconds == 0)
        {
            Reload();
        }
        else
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        IsRunning = _running is not null;
        CanResume = _running is null && _last is not null;
        if (_running is null)
        {
            TaskName = "Not tracking";
            Elapsed = string.Empty;
            Today = string.Empty;
            Detail = _last is null ? $"{HotkeyText} to start a task" : $"last: {_last.Task.Name}";
        }
        else
        {
            var now = _app.Clock.GetUtcNow();
            TaskName = _running.Task.Name;
            Elapsed = Duration.FormatHms(now - _running.Slice.Start);
            var today = _todayAtLoad + (now - _loadedAt);
            Today = $"today {Duration.FormatHmLabel(today)}";
            Detail = _running.Task.Planned is { } p ? $"planned {Duration.FormatHmLabel(p)}" : string.Empty;
        }

        OnPropertyChanged(nameof(Tooltip));
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private bool CanStartStop() => IsRunning || CanResume;

    /// <summary>Stops the running task, or resumes the last tracked task.</summary>
    [RelayCommand(CanExecute = nameof(CanStartStop))]
    private void StartStop()
    {
        try
        {
            if (_running is not null)
            {
                _app.Tracking.Stop();
            }
            else if (_last is not null)
            {
                _app.Tracking.Start(_last.Task.Id);
            }
        }
        catch (UnruhException)
        {
            // e.g. the last task was deleted meanwhile; the reload below shows the current state
        }

        _notifier.Notify();
    }

    [RelayCommand]
    private void Switch() => _openPicker();

    /// <summary>Edits the running task, or the last tracked one (e.g. to rename it).</summary>
    [RelayCommand(CanExecute = nameof(CanStartStop))]
    private void EditTask()
    {
        if (_last is not null)
        {
            _editTask(_last.Task.Id);
        }
    }

    [RelayCommand]
    private void OpenMain() => _openMain();

    [RelayCommand]
    private void OpenDayView() => _openDayView();

    /// <summary>Opens the log entry dialog (task, day and slice to choose).</summary>
    [RelayCommand]
    private void LogEntry() => _openLogEntry();

    /// <summary>The quick log field below the pen button is open.</summary>
    [ObservableProperty]
    public partial bool IsQuickLogOpen { get; set; }

    [ObservableProperty]
    public partial string QuickLogText { get; set; } = string.Empty;

    /// <summary>Placeholder of the quick log field: where the entry goes.</summary>
    [ObservableProperty]
    public partial string QuickLogHint { get; private set; } = string.Empty;

    /// <summary>Raised when the quick log field opens, to focus it.</summary>
    public event EventHandler? QuickLogOpened;

    /// <summary>Opens the one-line log field (pen button); without any tracked task the dialog opens instead.</summary>
    [RelayCommand]
    private void QuickLog()
    {
        if (IsQuickLogOpen)
        {
            IsQuickLogOpen = false;
            return;
        }

        var target = _running ?? _last;
        if (target is null)
        {
            _openLogEntry();
            return;
        }

        QuickLogHint = _running is not null ? $"What did you do?  → {target.Task.Name}" : $"What did you do?  → {target.Task.Name} (no slice)";
        IsQuickLogOpen = true;
        QuickLogOpened?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds the quick log text for the running task in its slice (or the last task) and closes the field.</summary>
    public void SubmitQuickLog()
    {
        if (string.IsNullOrWhiteSpace(QuickLogText))
        {
            IsQuickLogOpen = false;
            return;
        }

        try
        {
            _app.Log.AddQuick(QuickLogText);
            QuickLogText = string.Empty;
            IsQuickLogOpen = false;
        }
        catch (UnruhException ex)
        {
            QuickLogHint = ex.Message;
            QuickLogText = string.Empty;
            return;
        }

        _notifier.Notify();
    }
}
