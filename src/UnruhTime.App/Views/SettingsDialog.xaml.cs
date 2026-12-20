using System.Diagnostics;
using System.Globalization;
using System.Windows;
using Microsoft.Win32;
using UnruhTime.Core;
using UnruhTime.Core.Data;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Settings: autostart, report format, resume gap, hotkey, absence detection, database location.</summary>
public partial class SettingsDialog : Window
{
    private readonly UnruhApp _app;
    private readonly AppShell _shell;
    private readonly string _configuredDb;

    public SettingsDialog(UnruhApp app, AppShell shell)
    {
        InitializeComponent();
        _app = app;
        _shell = shell;
        Icon = AppIcons.WindowIcon;

        AutostartBox.IsChecked = Autostart.IsEnabled;
        if (Autostart.PointsElsewhere)
        {
            AutostartHint.Text = "The entry points to another copy of Unruh Time; saving updates it to this one.";
            AutostartHint.Visibility = Visibility.Visible;
        }

        DecimalBox.IsChecked = app.Settings.GetBool(ReportViewModel.DecimalHoursKey, false);
        OpacitySlider.Value = Math.Round(shell.MiniOpacity * 100);
        AbsenceBox.IsChecked = app.Absence.Enabled;
        ThresholdBox.Text = app.Absence.Threshold.TotalMinutes.ToString(CultureInfo.InvariantCulture);
        ResumeGapBox.Text = app.Tracking.ResumeGap.TotalSeconds.ToString(CultureInfo.InvariantCulture);
        UpdateHotkey();

        _configuredDb = AppConfig.Load().DatabasePath is { Length: > 0 } configured ? configured : UnruhDatabase.StandardPath;
        DbBox.Text = _configuredDb;
        var normalDefault = Path.GetFullPath(UnruhDatabase.DefaultPath);
        DbHint.Text = !string.Equals(normalDefault, app.Database.Path, StringComparison.OrdinalIgnoreCase)
            ? $"This window uses {app.Database.Path} (given with --db or UNRUH_DB). The setting applies to normal starts. A new location takes effect after a restart; an empty database is created if the file does not exist."
            : "A new location takes effect after a restart; an empty database is created if the file does not exist (existing data is not moved — copy unruh.db yourself).";
    }

    private void UpdateHotkey()
    {
        HotkeyText.Text = _shell.PickerHotkeyText;
        HotkeyHint.Text = _shell.IsHotkeyActive
            ? "Opens the task picker from anywhere."
            : "This combination is used by another program — please choose another one.";
    }

    private void ChangeHotkey_Click(object sender, RoutedEventArgs e)
    {
        _shell.ChangeHotkey(this);
        UpdateHotkey();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Database file",
            FileName = Path.GetFileName(DbBox.Text),
            InitialDirectory = Directory.Exists(Path.GetDirectoryName(DbBox.Text)) ? Path.GetDirectoryName(DbBox.Text) : AppConfig.DefaultFolder,
            Filter = "Unruh Time database (*.db)|*.db|All files (*.*)|*.*",
            OverwritePrompt = false, // choosing an existing database is the point
            AddExtension = true,
            DefaultExt = ".db",
        };
        if (dialog.ShowDialog(this) == true)
        {
            DbBox.Text = dialog.FileName;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(_app.Database.Path)!;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_app.Database.Path}\"") { UseShellExecute = true, WorkingDirectory = folder });
    }

    private void StandardDb_Click(object sender, RoutedEventArgs e) => DbBox.Text = UnruhDatabase.StandardPath;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var threshold = AbsenceSettings.ParseThreshold(ThresholdBox.Text);
            var resumeGap = ResumeSettings.ParseGap(ResumeGapBox.Text);
            var db = DbBox.Text.Trim();
            if (db.Length == 0)
            {
                throw new UnruhException("Please enter a database file.");
            }

            try
            {
                db = Path.GetFullPath(db);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new UnruhException($"'{db}' is not a valid file path.");
            }

            _app.Settings.SetBool(AbsenceSettings.EnabledKey, AbsenceBox.IsChecked == true);
            _app.Settings.Set(AbsenceSettings.ThresholdKey,
                threshold == AbsenceSettings.DefaultThreshold ? null : threshold.TotalMinutes.ToString(CultureInfo.InvariantCulture));
            _app.Settings.Set(ResumeSettings.GapKey,
                resumeGap == ResumeSettings.DefaultGap ? null : resumeGap.TotalSeconds.ToString(CultureInfo.InvariantCulture));
            _shell.SetDecimalHours(DecimalBox.IsChecked == true);
            _shell.SetMiniOpacity(OpacitySlider.Value / 100);

            if (AutostartBox.IsChecked == true)
            {
                Autostart.Set(true); // also repoints an entry of another copy
            }
            else if (Autostart.IsEnabled)
            {
                Autostart.Set(false);
            }

            var dbChanged = !string.Equals(db, Path.GetFullPath(_configuredDb), StringComparison.OrdinalIgnoreCase);
            if (dbChanged)
            {
                new AppConfig
                {
                    DatabasePath = string.Equals(db, UnruhDatabase.StandardPath, StringComparison.OrdinalIgnoreCase) ? null : db,
                }.Save();
            }

            DialogResult = true;

            if (dbChanged && MessageBox.Show(
                    Owner ?? Application.Current.MainWindow!,
                    $"Unruh Time will use\n{db}\nafter a restart. Restart now?",
                    "Database location",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _shell.Restart();
            }
        }
        catch (Exception ex) when (ex is UnruhException or IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
