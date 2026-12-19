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
    private readonly DispatcherTimer _timer;
    private RunningSlice? _running;
    private RunningSlice? _last;
    private TimeSpan _todayAtLoad;
    private DateTimeOffset _loadedAt;
    private int _ticks;

    public MiniViewModel(UnruhApp app, ChangeNotifier notifier, Action openPicker, Action openMain, Func<string> hotkeyText, Action openDayView, Action openLogEntry)
    {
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
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string TaskName { get; private set; } = "Not tracking";

    [ObservableProperty]
    public partial string Elapsed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Detail { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartStopCommand))]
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
            Detail = _last is null ? $"{HotkeyText} to start a task" : $"last: {_last.Task.Name}";
        }
        else
        {
            var now = _app.Clock.GetUtcNow();
            TaskName = _running.Task.Name;
            Elapsed = Duration.FormatHms(now - _running.Slice.Start);
            var today = _todayAtLoad + (now - _loadedAt);
            var planned = _running.Task.Planned is { } p ? $" · planned {Duration.FormatHm(p)}" : string.Empty;
            Detail = $"today {Duration.FormatHms(today)}{planned}";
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

    [RelayCommand]
    private void OpenMain() => _openMain();

    [RelayCommand]
    private void OpenDayView() => _openDayView();

    /// <summary>Writes a log entry for the running (or last) task.</summary>
    [RelayCommand]
    private void LogEntry() => _openLogEntry();
}
