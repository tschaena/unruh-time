using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;

namespace UnruhTime.App.ViewModels;

/// <summary>One task of the day report.</summary>
public sealed partial class DayReportLine : ObservableObject
{
    public DayReportLine(long taskId) => TaskId = taskId;

    public long TaskId { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PhaseName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDone { get; private set; }

    [ObservableProperty]
    public partial string DayText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ShareText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PlannedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOver { get; private set; }

    /// <summary>Hours, for the bar and for sorting.</summary>
    [ObservableProperty]
    public partial double DayHours { get; private set; }

    [ObservableProperty]
    public partial double TotalHours { get; private set; }

    [ObservableProperty]
    public partial double PlannedHours { get; private set; }

    /// <summary>The longest task of the day (bar scale).</summary>
    [ObservableProperty]
    public partial double ScaleHours { get; set; }

    public void Update(DayReportRow row, TimeSpan dayTotal, Func<TimeSpan, string> format)
    {
        Name = row.Task.Name;
        PhaseName = row.Phase.Name;
        Status = row.Task.State.ToString().ToLowerInvariant();
        IsDone = row.Task.State != TaskState.Open;
        DayText = format(row.OnDay);
        ShareText = dayTotal > TimeSpan.Zero ? $"{row.OnDay / dayTotal * 100:0} %" : string.Empty;
        TotalText = format(row.Total);
        PlannedText = row.Task.Planned is { } p ? format(p) : "–";
        IsOver = row.Total > row.Task.Planned;
        DayHours = row.OnDay.TotalHours;
        TotalHours = row.Total.TotalHours;
        PlannedHours = row.Task.Planned?.TotalHours ?? 0;
    }
}

/// <summary>The report tab, by day: the time per task of one day (SPEC 3.7).</summary>
public sealed partial class DayReportViewModel : ObservableObject, IDayNavigation
{
    private readonly UnruhApp _app;
    private readonly ReportViewModel _options;
    private bool _hasRunning;

    public DayReportViewModel(UnruhApp app, ChangeNotifier notifier, ReportViewModel options, DateOnly day)
    {
        _app = app;
        _options = options;
        Day = day;
        notifier.Changed += (_, _) => Reload();
        // "Decimal hours" is one setting for both reports (and the settings dialog).
        options.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReportViewModel.DecimalHours))
            {
                OnPropertyChanged(nameof(DecimalHours));
                Reload();
            }
        };
        // Live while tracking; otherwise picks up command-line changes.
        var ticks = 0;
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (IsVisible && (_hasRunning || ++ticks % 5 == 0))
            {
                Reload();
            }
        }, Dispatcher.CurrentDispatcher).Start();
        Reload();
    }

    public ObservableCollection<DayReportLine> Lines { get; } = [];

    /// <summary>Set by the main window: only the visible view ticks.</summary>
    public bool IsVisible
    {
        get;
        set
        {
            field = value;
            if (value)
            {
                Reload();
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsToday), nameof(PickedDate))]
    public partial DateOnly Day { get; set; }

    partial void OnDayChanged(DateOnly value) => Reload();

    public DateTime? PickedDate
    {
        get => Day.ToDateTime(TimeOnly.MinValue);
        set
        {
            if (value is { } date)
            {
                Day = DateOnly.FromDateTime(date);
            }
        }
    }

    public string Heading => Day.ToString("dddd, d MMMM yyyy");

    public bool IsToday => Day == LocalToday();

    public bool DecimalHours
    {
        get => _options.DecimalHours;
        set => _options.DecimalHours = value;
    }

    [ObservableProperty]
    public partial string TrackedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TaskCountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PhaseCountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SpanText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [RelayCommand]
    private void PreviousDay() => Day = Day.AddDays(-1);

    [RelayCommand]
    private void NextDay() => Day = Day.AddDays(1);

    [RelayCommand]
    private void Today() => Day = LocalToday();

    private string Format(TimeSpan value) => DecimalHours ? $"{Duration.FormatHours(value)} h" : Duration.FormatHmLabel(value);

    public void Reload()
    {
        var report = _app.Reports.ForDay(Day);
        _hasRunning = IsToday && _app.Tracking.GetRunning() is not null;

        // update in place so selection, sorting and scroll position survive
        var byId = Lines.ToDictionary(l => l.TaskId);
        var ids = report.Rows.Select(r => r.Task.Id).ToHashSet();
        foreach (var gone in Lines.Where(l => !ids.Contains(l.TaskId)).ToList())
        {
            Lines.Remove(gone);
        }

        var total = report.TotalOnDay;
        var scale = report.Rows.Select(r => r.OnDay.TotalHours).DefaultIfEmpty(0).Max();
        foreach (var row in report.Rows)
        {
            if (!byId.TryGetValue(row.Task.Id, out var line))
            {
                line = new DayReportLine(row.Task.Id);
                Lines.Add(line);
            }

            line.Update(row, total, Format);
            line.ScaleHours = scale;
        }

        TrackedText = Format(total);
        TaskCountText = report.Rows.Count.ToString();
        PhaseCountText = report.Rows.Select(r => r.Phase.Id).Distinct().Count().ToString();
        SpanText = report is { Start: { } start, End: { } end } ? $"{Time(start)} – {Time(end)}" : "–";
        IsEmpty = report.Rows.Count == 0;
        OnPropertyChanged(nameof(IsToday));
    }

    private string Time(DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, _app.Clock.LocalTimeZone);
        // a slice running over midnight ends the day at 24:00, not 00:00
        return DateOnly.FromDateTime(local.DateTime) > Day ? "24:00" : local.ToString("HH:mm");
    }

    private DateOnly LocalToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone).Date);
}
