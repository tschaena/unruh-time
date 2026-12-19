using System.Windows.Forms;

namespace UnruhTime.App.Shell;

/// <summary>The notification-area icon with its menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _miniItem;
    private bool? _running;

    public TrayIcon(AppShell shell)
    {
        _stopItem = new ToolStripMenuItem("Stop tracking", null, (_, _) => shell.StopTracking());
        _miniItem = new ToolStripMenuItem("Mini window", null, (_, _) => shell.ToggleMiniWindow());

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Open Unruh Time", null, (_, _) => shell.ShowMainWindow()) { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) });
        var switchItem = new ToolStripMenuItem("Switch task…", null, (_, _) => shell.ShowTaskPicker());
        menu.Items.Add(switchItem);
        menu.Items.Add(_stopItem);
        menu.Items.Add(new ToolStripMenuItem("Day view…", null, (_, _) => shell.ShowDayView()));
        menu.Items.Add(new ToolStripMenuItem("Log entry…", null, (_, _) => shell.ShowLogEntry())
        {
            ToolTipText = "Write down what you did, for the running task",
        });
        menu.Items.Add(new ToolStripMenuItem("Log book (Day)…", null, (_, _) => shell.ShowLog()));
        menu.Items.Add(new ToolStripMenuItem("Copy today's log as Markdown", null, (_, _) => shell.CopyTodaysLog()));
        menu.Items.Add(_miniItem);
        menu.Items.Add(new ToolStripMenuItem("Import tasks…", null, (_, _) => shell.ImportTasks())
        {
            ToolTipText = "Create or update tasks from a JSON or CSV list in the clipboard or a file",
        });
        menu.Items.Add(new ToolStripMenuItem("Change hotkey…", null, (_, _) => shell.ChangeHotkey()));
        var absenceItem = new ToolStripMenuItem("Detect absence", null, (_, _) => shell.IsAbsenceDetectionEnabled = !shell.IsAbsenceDetectionEnabled)
        {
            ToolTipText = "Ask what to do with the time when you come back after a break while a task runs",
        };
        menu.Items.Add(absenceItem);
        menu.Items.Add(new ToolStripMenuItem("Settings…", null, (_, _) => shell.ShowSettings()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => shell.Exit()));
        menu.Opening += (_, _) =>
        {
            _stopItem.Enabled = _running == true;
            _miniItem.Checked = shell.IsMiniWindowVisible;
            absenceItem.Checked = shell.IsAbsenceDetectionEnabled;
            switchItem.ShortcutKeyDisplayString = shell.IsHotkeyActive ? shell.PickerHotkeyText : $"{shell.PickerHotkeyText} (in use)";
        };

        _icon = new NotifyIcon
        {
            Icon = AppIcons.IdleIcon,
            Text = "Unruh Time",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                shell.ShowMainWindow();
            }
        };
    }

    /// <summary>Updates icon and tooltip; the tooltip is limited to 127 characters by Windows.</summary>
    public void Update(bool running, string tooltip)
    {
        if (_running != running)
        {
            _running = running;
            _icon.Icon = running ? AppIcons.RunningIcon : AppIcons.IdleIcon;
        }

        tooltip = tooltip.Length > 127 ? tooltip[..126] + "…" : tooltip;
        if (_icon.Text != tooltip)
        {
            _icon.Text = tooltip;
        }
    }

    public void ShowBalloon(string title, string text, bool warning = false)
        => _icon.ShowBalloonTip(5000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
