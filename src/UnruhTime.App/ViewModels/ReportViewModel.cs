using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;

namespace UnruhTime.App.ViewModels;

/// <summary>One task of the report.</summary>
public sealed partial class ReportLine : ObservableObject
{
    public ReportLine(long taskId) => TaskId = taskId;

    public long TaskId { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    public partial bool IsOver { get; private set; }

    [ObservableProperty]
    public partial string PlannedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ActualText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string DiffText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PercentText { get; private set; } = string.Empty;

    /// <summary>Hours, for the bar and for sorting.</summary>
    [ObservableProperty]
    public partial double PlannedHours { get; private set; }

    [ObservableProperty]
    public partial double ActualHours { get; private set; }

    [ObservableProperty]
    public partial double DiffHours { get; private set; }

    [ObservableProperty]
    public partial double PercentValue { get; private set; }

    /// <summary>The largest planned or actual value of the report (bar scale).</summary>
    [ObservableProperty]
    public partial double ScaleHours { get; set; }

    [ObservableProperty]
    public partial bool HasPlan { get; private set; }

    public void Update(ReportRow row, Func<TimeSpan, string> format)
    {
        Name = row.Task.Name;
        Status = row.Task.State.ToString().ToLowerInvariant();
        IsDone = row.Task.State != TaskState.Open;
        HasPlan = row.Planned is not null;
        IsOver = row.Difference > TimeSpan.Zero;
        PlannedHours = row.Planned?.TotalHours ?? 0;
        ActualHours = row.Actual.TotalHours;
        DiffHours = row.Difference?.TotalHours ?? 0;
        PercentValue = row.Percent ?? -1;
        PlannedText = row.Planned is { } p ? format(p) : "–";
        ActualText = format(row.Actual);
        DiffText = row.Difference is { } d ? (d > TimeSpan.Zero ? "+" : string.Empty) + format(d) : string.Empty;
        PercentText = row.Percent is { } pc ? $"{pc:0} %" : string.Empty;
    }
}

/// <summary>The report tab: planned vs. actual per task of a phase, totals and export (SPEC 3.7).</summary>
public sealed partial class ReportViewModel : ObservableObject
{
    public const string DecimalHoursKey = "report.decimalHours";

    private readonly UnruhApp _app;
    private bool _updatingPhases;

    public ReportViewModel(UnruhApp app, ChangeNotifier notifier)
    {
        _app = app;
        DecimalHours = app.Settings.GetBool(DecimalHoursKey, false);
        notifier.Changed += (_, _) => Reload();
        // Live while tracking (seconds are shown); otherwise picks up command-line changes.
        var ticks = 0;
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (IsVisible && (HasRunning || ++ticks % 5 == 0))
            {
                Reload();
            }
        }, Dispatcher.CurrentDispatcher).Start();
        Reload();
    }

    public ObservableCollection<PhaseItem> Phases { get; } = [];

    public ObservableCollection<ReportLine> Lines { get; } = [];

    /// <summary>Set by the main window: only the visible tab ticks.</summary>
    public bool IsVisible { get; set; }

    private bool HasRunning { get; set; }

    [ObservableProperty]
    public partial PhaseItem? SelectedPhase { get; set; }

    /// <summary>Durations as decimal hours ("2.25") instead of h:mm:ss.</summary>
    [ObservableProperty]
    public partial bool DecimalHours { get; set; }

    [ObservableProperty]
    public partial string Heading { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SubHeading { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PlannedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ActualText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string DiffText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PercentText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOver { get; private set; }

    [ObservableProperty]
    public partial string OverText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Shows a phase (e.g. the one selected on the Tasks tab).</summary>
    public void ShowPhase(long phaseId)
    {
        if (Phases.FirstOrDefault(p => p.Id == phaseId) is { } item)
        {
            SelectedPhase = item;
        }
    }

    partial void OnSelectedPhaseChanged(PhaseItem? value)
    {
        if (!_updatingPhases)
        {
            Reload();
        }
    }

    partial void OnDecimalHoursChanged(bool value)
    {
        _app.Settings.SetBool(DecimalHoursKey, value);
        Reload();
    }

    private string Format(TimeSpan value) => DecimalHours ? $"{Duration.FormatHours(value)} h" : Duration.FormatHmDisplay(value);

    public void Reload()
    {
        LoadPhases();
        if (SelectedPhase is null)
        {
            Lines.Clear();
            IsEmpty = true;
            return;
        }

        var report = _app.Reports.ForPhase(SelectedPhase.Id);
        var running = _app.Tracking.GetRunning();
        HasRunning = running?.Phase.Id == report.Phase.Id;

        // update in place so selection, sorting and scroll position survive
        var byId = Lines.ToDictionary(l => l.TaskId);
        var ids = report.Rows.Select(r => r.Task.Id).ToHashSet();
        foreach (var gone in Lines.Where(l => !ids.Contains(l.TaskId)).ToList())
        {
            Lines.Remove(gone);
        }

        var scale = report.Rows.Select(r => Math.Max(r.Actual.TotalHours, r.Planned?.TotalHours ?? 0)).DefaultIfEmpty(0).Max();
        foreach (var row in report.Rows)
        {
            if (!byId.TryGetValue(row.Task.Id, out var line))
            {
                line = new ReportLine(row.Task.Id);
                Lines.Add(line);
            }

            line.Update(row, Format);
            line.ScaleHours = scale;
        }

        var phase = report.Phase;
        Heading = phase.Name;
        SubHeading = string.Join("  ·  ", new[]
        {
            phase.IsDefault ? "default phase" : null,
            phase.State == PhaseState.Closed ? "closed" : "active",
            $"{report.Rows.Count} tasks",
            $"{report.Rows.Count(r => r.Task.State != TaskState.Open)} done",
        }.Where(x => x is not null));
        PlannedText = Format(report.TotalPlanned);
        ActualText = Format(report.TotalActual);
        var diff = report.TotalDifference;
        DiffText = (diff > TimeSpan.Zero ? "+" : string.Empty) + Format(diff);
        IsOver = diff > TimeSpan.Zero && report.TotalPlanned > TimeSpan.Zero;
        PercentText = report.TotalPercent is { } pc ? $"{pc:0} % of plan" : "nothing planned";
        var over = report.Rows.Count(r => r.Difference > TimeSpan.Zero);
        var unplanned = report.Rows.Count(r => r.Planned is null && r.Actual > TimeSpan.Zero);
        OverText = string.Join("  ·  ", new[]
        {
            over > 0 ? $"{over} over plan" : "none over plan",
            unplanned > 0 ? $"{unplanned} unplanned with time" : null,
        }.Where(x => x is not null));
        IsEmpty = report.Rows.Count == 0;
    }

    private void LoadPhases()
    {
        var phases = _app.Phases.List();
        var selectedId = SelectedPhase?.Id;
        _updatingPhases = true;
        try
        {
            if (phases.Count != Phases.Count || phases.Where((p, i) => Phases[i].Phase != p).Any())
            {
                Phases.Clear();
                foreach (var p in phases)
                {
                    Phases.Add(new PhaseItem(p));
                }
            }

            SelectedPhase = Phases.FirstOrDefault(p => p.Id == selectedId) ?? Phases.FirstOrDefault(p => p.Phase.IsDefault) ?? Phases.FirstOrDefault();
        }
        finally
        {
            _updatingPhases = false;
        }
    }

    // ---- export (same formats as "unruh export") ---------------------------------------

    [RelayCommand]
    private void ExportTasks(string format) => Export(slices: false, format);

    [RelayCommand]
    private void ExportSlices(string format) => Export(slices: true, format);

    private void Export(bool slices, string format)
    {
        if (SelectedPhase is null)
        {
            return;
        }

        var fmt = format == "json" ? ExportFormat.Json : ExportFormat.Csv;
        var dialog = new SaveFileDialog
        {
            Title = slices ? "Export time slices" : "Export tasks",
            FileName = $"{SafeFileName(SelectedPhase.Phase.Name)}-{(slices ? "slices" : "tasks")}.{format}",
            Filter = fmt == ExportFormat.Json ? "JSON (*.json)|*.json" : "CSV (*.csv)|*.csv",
            AddExtension = true,
        };
        if (dialog.ShowDialog(Application.Current?.MainWindow) != true)
        {
            return;
        }

        try
        {
            var text = slices ? _app.Export.Slices(SelectedPhase.Id, fmt) : _app.Export.Tasks(SelectedPhase.Id, fmt);
            File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnruhException)
        {
            MessageBox.Show(Application.Current?.MainWindow!, ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string SafeFileName(string name)
        => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
