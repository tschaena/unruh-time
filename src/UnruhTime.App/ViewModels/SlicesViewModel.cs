using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.Views;

namespace UnruhTime.App.ViewModels;

/// <summary>One line of the slices list: a slice, or (day view) a gap between two slices.</summary>
public sealed class SliceRow
{
    private SliceRow(SliceInfo? info, DateTimeOffset start, DateTimeOffset? end, TimeSpan duration, TimeZoneInfo zone, bool showDate)
    {
        Info = info;
        Start = start;
        End = end;
        var localStart = TimeZoneInfo.ConvertTime(start, zone);
        DateText = showDate ? localStart.ToString("ddd yyyy-MM-dd") : string.Empty;
        StartText = localStart.ToString("HH:mm");
        EndText = end is { } e ? TimeZoneInfo.ConvertTime(e, zone).ToString("HH:mm") : "running";
        DurationText = Duration.FormatHm(duration);
        Duration_ = duration;
    }

    public SliceInfo? Info { get; }

    public bool IsGap => Info is null;

    public bool IsRunning => Info?.Slice.IsRunning == true;

    public DateTimeOffset Start { get; }

    public DateTimeOffset? End { get; }

    public string DateText { get; }

    public string StartText { get; }

    public string EndText { get; }

    public string DurationText { get; }

    public TimeSpan Duration_ { get; }

    public string TaskText => Info is null ? "— gap —" : Info.Phase.IsDefault ? Info.Task.Name : $"{Info.Task.Name}  ·  {Info.Phase.Name}";

    public string Note => Info?.Slice.Note ?? string.Empty;

    public static SliceRow ForSlice(SliceInfo info, DateTimeOffset now, TimeZoneInfo zone, bool showDate)
        => new(info, info.Slice.Start, info.Slice.End, info.Slice.DurationAt(now), zone, showDate);

    public static SliceRow ForGap(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
        => new(null, start, end, end - start, zone, showDate: false);
}

/// <summary>Lists time slices of one task, or of one day across all tasks, and offers the corrections.</summary>
public sealed partial class SlicesViewModel : ObservableObject
{
    /// <summary>Gaps shorter than this are not shown in the day view.</summary>
    private static readonly TimeSpan MinGap = TimeSpan.FromMinutes(1);

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<SliceRow> _selection = [];

    private SlicesViewModel(UnruhApp app, ChangeNotifier notifier, TaskItem? task, DateOnly day)
    {
        _app = app;
        _notifier = notifier;
        Task = task;
        Day = day;
        _notifier.Changed += OnChanged;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => Reload(), Dispatcher.CurrentDispatcher);
        _timer.Start();
        Reload();
    }

    public static SlicesViewModel ForTask(UnruhApp app, ChangeNotifier notifier, TaskItem task)
        => new(app, notifier, task, DateOnly.FromDateTime(DateTime.Today));

    public static SlicesViewModel ForDay(UnruhApp app, ChangeNotifier notifier, DateOnly day)
        => new(app, notifier, null, day);

    public ObservableCollection<SliceRow> Rows { get; } = [];

    /// <summary>The task in task mode; null in day mode.</summary>
    public TaskItem? Task { get; private set; }

    public bool IsDayView => Task is null;

    public bool IsTaskView => Task is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(DayText))]
    public partial DateOnly Day { get; set; }

    public string Title => Task is { } t ? $"Time slices — {t.Name}" : $"Day view — {Day:dddd, d MMMM yyyy}";

    public string DayText => Day.ToString("ddd yyyy-MM-dd");

    [ObservableProperty]
    public partial string TotalText { get; private set; } = string.Empty;

    /// <summary>Raised when the task of a task view was deleted or merged away.</summary>
    public event EventHandler? TaskGone;

    public void Detach()
    {
        _timer.Stop();
        _notifier.Changed -= OnChanged;
    }

    public void SetSelection(IReadOnlyList<SliceRow> rows)
    {
        _selection = rows;
        EditCommand.NotifyCanExecuteChanged();
        SplitCommand.NotifyCanExecuteChanged();
        ReassignCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    partial void OnDayChanged(DateOnly value) => Reload();

    private void OnChanged(object? sender, EventArgs e) => Reload();

    public void Reload()
    {
        var now = _app.Clock.GetUtcNow();
        var zone = _app.Clock.LocalTimeZone;
        var rows = new List<SliceRow>();
        TimeSpan total;

        if (Task is { } task)
        {
            try
            {
                Task = _app.Tasks.Get(task.Id);
            }
            catch (UnruhException)
            {
                TaskGone?.Invoke(this, EventArgs.Empty);
                return;
            }

            var slices = _app.Slices.OfTask(task.Id);
            rows.AddRange(slices.Select(s => SliceRow.ForSlice(s, now, zone, showDate: true)));
            total = slices.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.Slice.DurationAt(now));
            TotalText = $"{slices.Count} slices  ·  total {Duration.FormatHm(total)}";
            OnPropertyChanged(nameof(Title));
        }
        else
        {
            var (from, to) = _app.Slices.DayRange(Day);
            var slices = _app.Slices.Between(from, to);
            total = TimeSpan.Zero;
            DateTimeOffset? previousEnd = null;
            foreach (var s in slices)
            {
                if (previousEnd is { } pe && s.Slice.Start - pe >= MinGap)
                {
                    rows.Add(SliceRow.ForGap(pe, s.Slice.Start, zone));
                }

                rows.Add(SliceRow.ForSlice(s, now, zone, showDate: false));
                var clippedStart = s.Slice.Start < from ? from : s.Slice.Start;
                var end = s.Slice.End ?? now;
                var clippedEnd = end > to ? to : end;
                total += clippedEnd - clippedStart;
                previousEnd = s.Slice.End;
                if (previousEnd is null)
                {
                    break; // running slice is the last one
                }
            }

            var gaps = rows.Where(r => r.IsGap).Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration_);
            TotalText = $"{slices.Count} slices  ·  tracked {Duration.FormatHm(total)}  ·  gaps {Duration.FormatHm(gaps)}";
        }

        // keep selection by slice id across reloads
        var selectedIds = _selection.Where(r => r.Info is not null).Select(r => r.Info!.Slice.Id).ToHashSet();
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        SelectionRestore?.Invoke(this, Rows.Where(r => r.Info is not null && selectedIds.Contains(r.Info.Slice.Id)).ToList());
    }

    /// <summary>Asks the view to re-select these rows after a reload.</summary>
    public event EventHandler<IReadOnlyList<SliceRow>>? SelectionRestore;

    // ---- navigation (day view) ---------------------------------------------------------

    [RelayCommand]
    private void PreviousDay() => Day = Day.AddDays(-1);

    [RelayCommand]
    private void NextDay() => Day = Day.AddDays(1);

    [RelayCommand]
    private void Today() => Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone).Date);

    // ---- commands ------------------------------------------------------------------------

    private bool SingleSlice() => _selection is [{ IsGap: false }];

    private bool SingleSliceOrGap() => _selection.Count == 1;

    private bool AnySlices() => _selection.Count > 0 && _selection.All(r => !r.IsGap);

    [RelayCommand]
    private void Add()
    {
        // default: in task view the end of the last slice, in day view the start of the day view's last gap or 09:00
        var zone = _app.Clock.LocalTimeZone;
        var day = IsDayView ? Day : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), zone).Date);
        OpenSliceDialog(null, Task, day, null, null);
    }

    /// <summary>Edits the selected slice, or fills the selected gap with a new slice.</summary>
    [RelayCommand(CanExecute = nameof(SingleSliceOrGap))]
    private void Edit()
    {
        if (_selection is not [var row])
        {
            return;
        }

        var zone = _app.Clock.LocalTimeZone;
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(row.Start, zone).Date);
        if (row.IsGap)
        {
            OpenSliceDialog(null, null, day, row.Start, row.End);
        }
        else
        {
            OpenSliceDialog(row.Info, row.Info!.Task, day, row.Start, row.End);
        }
    }

    [RelayCommand(CanExecute = nameof(SingleSlice))]
    private void Split()
    {
        if (_selection is not [{ Info: { } info }])
        {
            return;
        }

        var dialog = new SplitDialog(_app, info, TaskChoices.Load(_app)) { Owner = OwnerWindow };
        if (dialog.ShowDialog() == true)
        {
            _notifier.Notify();
        }
    }

    [RelayCommand(CanExecute = nameof(AnySlices))]
    private void Reassign()
    {
        var ids = _selection.Where(r => r.Info is not null).Select(r => r.Info!.Slice.Id).ToList();
        var choices = TaskChoices.Load(_app);
        var taskId = ChooserDialog.ChooseTask(
            OwnerWindow,
            "Reassign time slices",
            ids.Count == 1 ? "Move this slice to task:" : $"Move these {ids.Count} slices to task:",
            choices,
            _app);
        if (taskId is null)
        {
            return;
        }

        Run(() => _app.Slices.Reassign(ids, taskId.Value));
    }

    [RelayCommand(CanExecute = nameof(AnySlices))]
    private void Delete()
    {
        var rows = _selection.Where(r => r.Info is not null).ToList();
        var total = rows.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration_);
        var text = rows.Count == 1
            ? $"Delete this slice ({rows[0].StartText}–{rows[0].EndText}, {Duration.FormatHm(total)})?"
            : $"Delete these {rows.Count} slices ({Duration.FormatHm(total)} in total)?";
        if (rows.Any(r => r.IsRunning))
        {
            text += "\n\nThe running slice is among them; tracking stops.";
        }

        if (MessageBox.Show(OwnerWindow!, text, "Delete time slices", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
        {
            Run(() => _app.Slices.Delete(rows.Select(r => r.Info!.Slice.Id)));
        }
    }

    // ---- helpers -------------------------------------------------------------------------

    /// <summary>The window showing this view model (set by the view).</summary>
    public Window? OwnerWindow { get; set; }

    private void OpenSliceDialog(SliceInfo? existing, TaskItem? task, DateOnly day, DateTimeOffset? start, DateTimeOffset? end)
    {
        var dialog = new SliceDialog(_app, existing, task, day, start, end, TaskChoices.Load(_app, include: task)) { Owner = OwnerWindow };
        if (dialog.ShowDialog() == true)
        {
            _notifier.Notify();
        }
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (UnruhException ex)
        {
            MessageBox.Show(OwnerWindow!, ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _notifier.Notify();
    }
}
