using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using UnruhTime.Core;
using UnruhTime.App.ViewModels;
using UnruhTime.App.Views;

namespace UnruhTime.App.Shell;

/// <summary>
/// Owns the windows, the tray icon and the global hotkey, and connects them. The app keeps running
/// in the tray when the main window is closed; it ends only via "Exit".
/// </summary>
public sealed class AppShell : IDisposable
{
    private const string MiniVisibleKey = "mini.visible";
    private const string MiniLeftKey = "mini.left";
    private const string MiniTopKey = "mini.top";
    private const string MiniWidthKey = "mini.width";
    private const string MiniScaleKey = "mini.scale";
    private const string MiniOpacityKey = "mini.opacity";
    private const string TrayHintShownKey = "tray.hintShown";

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier = new();
    private readonly MainWindow _main;
    private readonly MiniViewModel _miniViewModel;
    private readonly MiniWindow _mini;
    private readonly TrayIcon _tray;
    private readonly GlobalHotkey _hotkeys = new();
    private readonly System.Windows.Threading.DispatcherTimer _settingsWatch;
    private readonly System.Windows.Threading.DispatcherTimer _screenCheck;
    private PickerWindow? _picker;
    private readonly AbsenceMonitor _absence;
    private readonly List<Absence> _pendingAbsences = [];
    private AwayDialog? _awayDialog;
    private bool _exiting;
    private Hotkey _pickerHotkey = Hotkey.Default;
    private string? _hotkeySetting;

    public AppShell(UnruhApp app)
    {
        _app = app;

        _main = new MainWindow { DataContext = new MainViewModel(app, _notifier), Icon = AppIcons.WindowIcon };
        _main.Closing += (_, e) =>
        {
            if (_exiting)
            {
                return;
            }

            // Closing the main window keeps the app running in the tray.
            e.Cancel = true;
            _main.Hide();
            if (!_app.Settings.GetBool(TrayHintShownKey, false))
            {
                _tray?.ShowBalloon("Unruh Time is still running", $"Tracking continues in the background. Use the tray icon or {PickerHotkeyText}; exit from the tray menu.");
                _app.Settings.SetBool(TrayHintShownKey, true);
            }
        };
        var mainViewModel = (MainViewModel)_main.DataContext;
        mainViewModel.ToggleMiniRequested += (_, _) => ToggleMiniWindow();
        mainViewModel.SettingsRequested += (_, _) => ShowSettings();

        _miniViewModel = new MiniViewModel(app, _notifier, ShowTaskPicker, ShowMainWindow, () => PickerHotkeyText, ShowDayView, ShowLogEntry, EditTask);
        _mini = new MiniWindow(_miniViewModel) { Icon = AppIcons.WindowIcon };
        _mini.IdleOpacity = MiniOpacity;
        _mini.HideRequested += (_, _) => SetMiniVisible(false);
        _mini.Moved += (_, _) => SaveMiniPosition();
        _mini.Resized += (_, _) => SaveMiniSize();

        // Monitor unplugged (undocking), resolution or taskbar changed: pull the mini window back into
        // view. Checked a moment later because Windows itself is still rearranging windows then.
        _screenCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _screenCheck.Tick += (_, _) =>
        {
            _screenCheck.Stop();
            _mini.FitToScreen();
        };
        SystemEvents.DisplaySettingsChanged += OnScreensChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;

        _tray = new TrayIcon(this);
        _miniViewModel.Updated += (_, _) => _tray.Update(_miniViewModel.IsRunning, _miniViewModel.Tooltip);
        _tray.Update(_miniViewModel.IsRunning, _miniViewModel.Tooltip);

        _absence = new AbsenceMonitor(app);
        _absence.AbsenceDetected += (_, absence) => ShowAbsence(absence);

        // Pick up a hotkey changed with "unruh config set hotkey.picker ..." while the app runs.
        _settingsWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _settingsWatch.Tick += (_, _) =>
        {
            if (_app.Settings.Get(SettingKeys.PickerHotkey) != _hotkeySetting)
            {
                ApplyHotkeyFromSettings(notify: true);
            }
        };
    }

    public string PickerHotkeyText => _pickerHotkey.ToString();

    /// <summary>True if the picker hotkey is registered (not taken by another program).</summary>
    public bool IsHotkeyActive { get; private set; }

    public bool IsMiniWindowVisible => _mini.IsVisible;

    public Window MainWindow => _main;

    public void Start(bool showMain = true)
    {
        if (showMain)
        {
            _main.Show();
        }

        if (_app.Settings.GetBool(MiniVisibleKey, true))
        {
            ShowMini();
        }

        ApplyHotkeyFromSettings(notify: true);
        _settingsWatch.Start();

        // Tracking went on while the app was closed (or crashed)? Ask what to do with that time.
        if (_app.Absence.CheckAfterStart(_app.Tracking) is { } missed)
        {
            ShowAbsence(missed);
        }

        _absence.Start();
    }

    /// <summary>
    /// Shows the "welcome back" dialog. If one is still open, an absence that followed shortly after
    /// extends it; others wait until it is answered.
    /// </summary>
    private void ShowAbsence(Absence absence)
    {
        if (_awayDialog is not null)
        {
            var last = _pendingAbsences.Count > 0 ? _pendingAbsences[^1] : _awayDialog.Absence;
            if (_app.Absence.Merge(last, absence, _app.Tracking) is not { } merged)
            {
                _pendingAbsences.Add(absence);
            }
            else if (_pendingAbsences.Count > 0)
            {
                _pendingAbsences[^1] = merged;
            }
            else
            {
                _awayDialog.Update(merged);
                _awayDialog.Activate();
            }

            return;
        }

        _awayDialog = new AwayDialog(_app, absence);
        _awayDialog.Applied += (_, _) => _notifier.Notify();
        _awayDialog.Closed += (_, _) =>
        {
            _awayDialog = null;
            if (!_exiting && _pendingAbsences.Count > 0)
            {
                var next = _pendingAbsences[0];
                _pendingAbsences.RemoveAt(0);
                ShowAbsence(next);
            }
        };
        _awayDialog.Show();
        _awayDialog.Activate();
    }

    /// <summary>Opens the dialog to record a new picker hotkey.</summary>
    public void ChangeHotkey(Window? owner = null)
    {
        var dialog = new HotkeyDialog(_pickerHotkey, IsHotkeyActive, TrySetHotkey);
        if (owner is not null)
        {
            dialog.Owner = owner;
        }
        else if (_main.IsVisible)
        {
            dialog.Owner = _main;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.ShowDialog();
    }

    /// <summary>Registers and saves a new picker hotkey; keeps the old one if the new one is taken.</summary>
    private string? TrySetHotkey(Hotkey hotkey)
    {
        var previous = _pickerHotkey;
        var previousActive = IsHotkeyActive;
        _hotkeys.UnregisterAll();
        if (!_hotkeys.Register(hotkey, ShowTaskPicker))
        {
            if (previousActive)
            {
                _hotkeys.Register(previous, ShowTaskPicker);
            }

            return $"{hotkey} is already used by another program. Try another combination.";
        }

        _pickerHotkey = hotkey;
        IsHotkeyActive = true;
        _hotkeySetting = hotkey == Hotkey.Default ? null : hotkey.ToString();
        _app.Settings.Set(SettingKeys.PickerHotkey, _hotkeySetting);
        _miniViewModel.Reload();
        return null;
    }

    private void ApplyHotkeyFromSettings(bool notify)
    {
        _hotkeySetting = _app.Settings.Get(SettingKeys.PickerHotkey);
        var hotkey = Hotkey.Default;
        if (_hotkeySetting is not null && !Hotkey.TryParse(_hotkeySetting, out hotkey, out var error))
        {
            hotkey = Hotkey.Default;
            if (notify)
            {
                _tray.ShowBalloon("Invalid hotkey setting", $"{error} Using {Hotkey.Default}.", warning: true);
            }
        }

        _hotkeys.UnregisterAll();
        _pickerHotkey = hotkey!;
        IsHotkeyActive = _hotkeys.Register(_pickerHotkey, ShowTaskPicker);
        _miniViewModel.Reload();
        if (!IsHotkeyActive && notify)
        {
            _tray.ShowBalloon(
                "Hotkey not available",
                $"{_pickerHotkey} is already used by another program. Choose another one: tray menu → Settings…",
                warning: true);
        }
    }

    public void ShowMainWindow()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized)
        {
            _main.WindowState = WindowState.Normal;
        }

        _main.Activate();
    }

    public void ShowTaskPicker()
    {
        if (_picker is not null)
        {
            _picker.Activate();
            return;
        }

        _picker = new PickerWindow(new PickerViewModel(_app, _notifier));
        _picker.Closed += (_, _) => _picker = null;
        _picker.Show();
        _picker.Activate();
    }

    /// <summary>True after <see cref="Restart"/>: the app starts again once it has exited.</summary>
    public bool RestartRequested { get; private set; }

    /// <summary>Opens the settings dialog.</summary>
    public void ShowSettings()
    {
        var dialog = new SettingsDialog(_app, this);
        if (_main.IsVisible)
        {
            dialog.Owner = _main;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (dialog.ShowDialog() == true)
        {
            _absence.Check();
            _notifier.Notify();
        }
    }

    /// <summary>Opacity of the mini window while idle (0.3–1).</summary>
    public double MiniOpacity
        => Math.Clamp(_app.Settings.GetDouble(MiniOpacityKey) ?? MiniWindow.DefaultOpacity, MiniWindow.MinOpacity, 1);

    public void SetMiniOpacity(double value)
    {
        value = Math.Clamp(value, MiniWindow.MinOpacity, 1);
        _app.Settings.Set(MiniOpacityKey, Math.Abs(value - MiniWindow.DefaultOpacity) < 0.001 ? null : value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        _mini.IdleOpacity = value;
    }

    public void SetDecimalHours(bool value) => ((MainViewModel)_main.DataContext).Report.DecimalHours = value;

    /// <summary>Exits and starts the app again (e.g. after changing the database location).</summary>
    public void Restart()
    {
        RestartRequested = true;
        Exit();
    }

    /// <summary>Shows the main window on the Journal tab (today).</summary>
    public void ShowDayView()
    {
        ((MainViewModel)_main.DataContext).ShowDayView();
        ShowMainWindow();
    }

    /// <summary>
    /// Asks for a log entry for the running task (or, if none runs, the last one), e.g. from the mini
    /// window or the tray, without opening the main window.
    /// </summary>
    public void ShowLogEntry()
    {
        var task = (_app.Tracking.GetRunning() ?? _app.Tracking.GetLast())?.Task;
        if (LogEntryDialog.ShowAdd(_app, _main.IsVisible ? _main : null, task))
        {
            _notifier.Notify();
        }
    }

    /// <summary>Opens the edit dialog of a task from the mini window, without opening the main window.</summary>
    public void EditTask(long taskId)
    {
        try
        {
            var task = _app.Tasks.Get(taskId);
            var result = TaskDialog.Show(_main.IsVisible ? _main : null, "Edit task", task, _app.Tags.TagsOf(taskId), _app.Tags.List());
            if (result is null)
            {
                return;
            }

            // read again: the task may have changed while the dialog was open
            result.ApplyTo(_app, _app.Tasks.Get(taskId));
        }
        catch (UnruhException ex)
        {
            MessageBox.Show(ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _notifier.Notify();
    }

    /// <summary>Copies today's log entries as Markdown (tray menu).</summary>
    public void CopyTodaysLog()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone).Date);
        var markdown = _app.Log.Markdown(today);
        if (markdown.Length == 0)
        {
            _tray.ShowBalloon("No log entries today", "Write one with \"Log entry…\" in the tray menu or the mini window.");
        }
        else if (!ClipboardText.TrySet(markdown))
        {
            _tray.ShowBalloon("Clipboard in use", "Another program holds the clipboard. Please try again.", warning: true);
        }
    }

    /// <summary>Opens the main window and imports a task list from the clipboard (tray menu).</summary>
    public void ImportTasks()
    {
        ShowMainWindow();
        ((MainViewModel)_main.DataContext).ImportTasksFrom(null);
    }

    public void StopTracking()
    {
        try
        {
            _app.Tracking.Stop();
        }
        catch (UnruhException ex)
        {
            MessageBox.Show(ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _notifier.Notify();
    }

    public void ToggleMiniWindow() => SetMiniVisible(!_mini.IsVisible);

    public void Exit()
    {
        _exiting = true;
        _absence.HeartbeatNow();
        _awayDialog?.Close();
        _picker?.Close();
        _main.Close();
        _mini.Close();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnScreensChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        _screenCheck.Stop();
        _settingsWatch.Stop();
        _absence.Dispose();
        _hotkeys.Dispose();
        _tray.Dispose();
    }

    private void SetMiniVisible(bool visible)
    {
        if (visible)
        {
            ShowMini();
        }
        else
        {
            _mini.Hide();
        }

        _app.Settings.SetBool(MiniVisibleKey, visible);
    }

    private void ShowMini()
    {
        if (!_mini.IsVisible)
        {
            PlaceMini();
            _mini.Show();
            _mini.FitToScreen();
        }
    }

    // SystemEvents may be raised on another thread.
    private void OnScreensChanged(object? sender, EventArgs e) => _mini.Dispatcher.BeginInvoke((Action)ScheduleScreenCheck);

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _mini.Dispatcher.BeginInvoke((Action)ScheduleScreenCheck);
        }
    }

    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.WorkArea))
        {
            _mini.Dispatcher.BeginInvoke((Action)ScheduleScreenCheck);
        }
    }

    private void ScheduleScreenCheck()
    {
        _screenCheck.Stop();
        _screenCheck.Start();
    }

    /// <summary>
    /// Restores the saved size and position, otherwise bottom right above the taskbar. A position that is
    /// no longer (fully) on a screen is corrected by <see cref="ScreenFit"/> once the window is shown.
    /// </summary>
    private void PlaceMini()
    {
        _mini.ApplySize(_app.Settings.GetDouble(MiniWidthKey) ?? MiniWindow.DefaultWidth, _app.Settings.GetDouble(MiniScaleKey) ?? 1);
        var work = SystemParameters.WorkArea;
        var left = _app.Settings.GetDouble(MiniLeftKey);
        var top = _app.Settings.GetDouble(MiniTopKey);

        if (left is { } l && top is { } t)
        {
            _mini.Left = l;
            _mini.Top = t;
        }
        else
        {
            _mini.Left = work.Right - _mini.Width - 16;
            _mini.Top = work.Bottom - (90 * _mini.Scale);
        }
    }

    private void SaveMiniPosition()
    {
        if (_mini.IsVisible && !double.IsNaN(_mini.Left) && !double.IsNaN(_mini.Top))
        {
            _app.Settings.SetDouble(MiniLeftKey, _mini.Left);
            _app.Settings.SetDouble(MiniTopKey, _mini.Top);
        }
    }

    private void SaveMiniSize()
    {
        _app.Settings.SetDouble(MiniWidthKey, _mini.BaseWidth);
        _app.Settings.SetDouble(MiniScaleKey, _mini.Scale);
        SaveMiniPosition();
    }
}
