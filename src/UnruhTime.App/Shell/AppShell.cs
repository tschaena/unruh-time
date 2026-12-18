using System.Windows;
using System.Windows.Input;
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
    private const string TrayHintShownKey = "tray.hintShown";

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier = new();
    private readonly MainWindow _main;
    private readonly MiniViewModel _miniViewModel;
    private readonly MiniWindow _mini;
    private readonly TrayIcon _tray;
    private readonly GlobalHotkey _hotkeys = new();
    private readonly System.Windows.Threading.DispatcherTimer _settingsWatch;
    private PickerWindow? _picker;
    private readonly AbsenceMonitor _absence;
    private readonly Queue<Absence> _pendingAbsences = new();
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

        _miniViewModel = new MiniViewModel(app, _notifier, ShowTaskPicker, ShowMainWindow, () => PickerHotkeyText, ShowDayView);
        _mini = new MiniWindow(_miniViewModel) { Icon = AppIcons.WindowIcon };
        _mini.HideRequested += (_, _) => SetMiniVisible(false);
        _mini.Moved += (_, _) => SaveMiniPosition();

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

    /// <summary>Whether absence detection is on (tray menu checkbox).</summary>
    public bool IsAbsenceDetectionEnabled
    {
        get => _app.Absence.Enabled;
        set
        {
            _app.Settings.SetBool(AbsenceSettings.EnabledKey, value);
            _absence.Check();
        }
    }

    /// <summary>Shows the "welcome back" dialog; further absences wait until it is answered.</summary>
    private void ShowAbsence(Absence absence)
    {
        if (_awayDialog is not null)
        {
            _pendingAbsences.Enqueue(absence);
            return;
        }

        _awayDialog = new AwayDialog(_app, absence);
        _awayDialog.Applied += (_, _) => _notifier.Notify();
        _awayDialog.Closed += (_, _) =>
        {
            _awayDialog = null;
            if (!_exiting && _pendingAbsences.TryDequeue(out var next))
            {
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
                $"{_pickerHotkey} is already used by another program. Choose another one: tray menu → Change hotkey…",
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

    public void SetDecimalHours(bool value) => ((MainViewModel)_main.DataContext).Report.DecimalHours = value;

    /// <summary>Exits and starts the app again (e.g. after changing the database location).</summary>
    public void Restart()
    {
        RestartRequested = true;
        Exit();
    }

    /// <summary>Shows the main window on the day tab (today).</summary>
    public void ShowDayView()
    {
        ((MainViewModel)_main.DataContext).ShowDayView();
        ShowMainWindow();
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
        }
    }

    /// <summary>Restores the saved position if it is still on a screen, otherwise bottom right above the taskbar.</summary>
    private void PlaceMini()
    {
        var work = SystemParameters.WorkArea;
        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var left = _app.Settings.GetDouble(MiniLeftKey);
        var top = _app.Settings.GetDouble(MiniTopKey);

        if (left is { } l && top is { } t && virtualScreen.Contains(new Point(l + 40, t + 20)))
        {
            _mini.Left = l;
            _mini.Top = t;
        }
        else
        {
            _mini.Left = work.Right - _mini.Width - 16;
            _mini.Top = work.Bottom - 90;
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
}
