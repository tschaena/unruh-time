using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using UnruhTime.Core;
using UnruhTime.Core.IO;
using UnruhTime.Core.Services;

namespace UnruhTime.App.Views;

/// <summary>
/// Imports a task list (JSON or CSV) from the clipboard or a file, with a preview of what changes,
/// e.g. the plan copied at the end of a weekly planning.
/// </summary>
public partial class ImportDialog : Window
{
    /// <summary>Setting: remember whether the previous default phase is closed on import.</summary>
    public const string ClosePreviousKey = "import.closePrevious";

    private readonly UnruhApp _app;
    private ImportFile? _file;
    private ImportPlan? _plan;
    private Phase? _target;
    private Phase? _currentDefault;
    private bool _loading;

    private ImportDialog(UnruhApp app)
    {
        _app = app;
        InitializeComponent();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                LoadClipboard();
                e.Handled = true;
            }
        };
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) => LoadData(e.Data, "dropped text");
    }

    /// <summary>
    /// Shows the dialog, reading <paramref name="filePath"/> or else the clipboard. Returns the name of the
    /// phase the tasks were imported into, or null if cancelled.
    /// </summary>
    public static string? Show(UnruhApp app, Window? owner, string? filePath = null)
    {
        var dialog = new ImportDialog(app);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (filePath is not null)
        {
            dialog.LoadFile(filePath);
        }
        else
        {
            dialog.LoadClipboard();
        }

        return dialog.ShowDialog() == true ? dialog._plan?.PhaseName : null;
    }

    /// <summary>True if the data holds a single .json, .csv or .txt file (to accept drops on other windows).</summary>
    public static bool IsImportFile(IDataObject data, out string path)
    {
        path = string.Empty;
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
            && Path.GetExtension(files[0]).ToLowerInvariant() is ".json" or ".csv" or ".txt")
        {
            path = files[0];
            return true;
        }

        return false;
    }

    // ---- loading -------------------------------------------------------------------------

    private void LoadClipboard()
    {
        IDataObject? data;
        try
        {
            data = Clipboard.GetDataObject();
        }
        catch (COMException)
        {
            ShowError("The clipboard is in use by another program. Try again.");
            return;
        }

        if (data is null || !LoadData(data, "clipboard"))
        {
            Load(null, "Clipboard", "The clipboard holds no task list. Copy one (JSON or CSV), or open a file.");
        }
    }

    /// <summary>Loads a file or text from the clipboard or a drop; false if it holds neither.</summary>
    private bool LoadData(IDataObject data, string what)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            LoadFile(files[0]);
            return true;
        }

        if (data.GetData(DataFormats.UnicodeText) is string { Length: > 0 } text)
        {
            Load(() => ImportReader.Parse(text), $"From the {what}", $"The {what} holds no task list: ");
            return true;
        }

        return false;
    }

    private void LoadFile(string path)
        => Load(() => ImportReader.ReadFile(path), $"From {Path.GetFileName(path)}", "");

    /// <summary>Reads the task list and shows the preview, or the error prefixed by <paramref name="errorPrefix"/>.</summary>
    private void Load(Func<ImportFile>? read, string source, string errorPrefix)
    {
        SourceText.Text = source;
        _file = null;
        _plan = null;
        try
        {
            if (read is null)
            {
                ShowError(errorPrefix);
                return;
            }

            _file = read();
            _currentDefault = _app.Phases.GetDefault();
            _target = _file.Phase is null ? _currentDefault : _app.Phases.Find(_file.Phase);

            _loading = true;
            DefaultBox.IsChecked = _file.MakeDefault || _target is null || _target.IsDefault;
            CloseBox.IsChecked = _app.Settings.GetBool(ClosePreviousKey, false);
            _loading = false;
            UpdatePreview();
        }
        catch (Exception ex) when (ex is UnruhException or IOException or UnauthorizedAccessException)
        {
            _loading = false;
            ShowError(errorPrefix + ex.Message);
        }
    }

    // ---- preview -------------------------------------------------------------------------

    private ImportOptions Options()
    {
        var makeDefault = DefaultBox.IsChecked == true;
        return new ImportOptions(
            MakeDefault: makeDefault,
            ClosePrevious: makeDefault && CloseBox.Visibility == Visibility.Visible && CloseBox.IsChecked == true);
    }

    private void UpdatePreview()
    {
        if (_file is null)
        {
            return;
        }

        var isDefault = _target?.IsDefault == true;
        DefaultBox.IsEnabled = !isDefault;
        CloseBox.Visibility = isDefault || _currentDefault is null ? Visibility.Collapsed : Visibility.Visible;
        CloseBox.Content = $"Close the previous default phase '{_currentDefault?.Name}'";
        CloseBox.IsEnabled = DefaultBox.IsChecked == true;

        try
        {
            _plan = _app.Import.Preview(_file, Options());
        }
        catch (UnruhException ex)
        {
            _plan = null;
            ShowError(ex.Message, keepPreview: true);
            return;
        }

        ErrorText.Visibility = Visibility.Collapsed;
        PreviewPanel.Visibility = Visibility.Visible;
        PhaseText.Text = _plan.CreatesPhase ? $"New phase '{_plan.PhaseName}'"
            : isDefault ? $"Phase '{_plan.PhaseName}' (default phase)"
            : _target?.State == PhaseState.Closed ? $"Phase '{_plan.PhaseName}' (closed)"
            : $"Phase '{_plan.PhaseName}'";
        ChangesList.ItemsSource = _plan.Changes
            .OrderBy(c => c.Action == ImportAction.Unchanged)
            .Select(ChangeLine.From)
            .ToList();
        SummaryText.Text = $"{_plan.Count(ImportAction.Create)} new, {_plan.Count(ImportAction.Update)} updated, "
                           + $"{_plan.Count(ImportAction.Unchanged)} unchanged";
        ImportButton.IsEnabled = _plan.CreatesPhase || _plan.MakesDefault || _plan.ClosesPhase is not null
                                 || _plan.Changes.Any(c => c.Action != ImportAction.Unchanged);
    }

    private void ShowError(string message, bool keepPreview = false)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        if (!keepPreview)
        {
            PreviewPanel.Visibility = Visibility.Collapsed;
        }

        ImportButton.IsEnabled = false;
    }

    // ---- events --------------------------------------------------------------------------

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading && IsLoaded)
        {
            UpdatePreview();
        }
    }

    private void Paste_Click(object sender, RoutedEventArgs e) => LoadClipboard();

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import tasks",
            Filter = "Task lists (*.json;*.csv)|*.json;*.csv;*.txt|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            LoadFile(dialog.FileName);
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            _plan = _app.Import.Run(_file, Options());
        }
        catch (UnruhException ex)
        {
            ShowError(ex.Message, keepPreview: true);
            return;
        }

        if (CloseBox.Visibility == Visibility.Visible && CloseBox.IsEnabled)
        {
            _app.Settings.SetBool(ClosePreviousKey, CloseBox.IsChecked == true);
        }

        DialogResult = true;
    }

    /// <summary>One line of the preview: "+" new, "~" updated, "=" unchanged.</summary>
    internal sealed record ChangeLine(string Mark, string Name, string Detail, string? Description)
    {
        public static ChangeLine From(ImportChange c)
        {
            var planned = c.Task.Planned ?? c.Existing?.Planned;
            var plannedText = planned is { } p ? Duration.FormatHm(p) : "";
            return c.Action switch
            {
                ImportAction.Create => new("+", c.Task.Name, plannedText, c.Task.Description),
                ImportAction.Update when c.Task.Planned is { } next && next != c.Existing!.Planned => new(
                    "~", c.Task.Name,
                    $"{(c.Existing.Planned is { } old ? Duration.FormatHm(old) : "–")} → {Duration.FormatHm(next)}",
                    c.Task.Description ?? c.Existing.Description),
                ImportAction.Update => new("~", c.Task.Name, $"{plannedText}  (description)", c.Task.Description),
                _ => new("=", c.Task.Name, plannedText, c.Existing?.Description),
            };
        }
    }
}
