using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.Views;

namespace UnruhTime.App.ViewModels;

/// <summary>One card of the slices list: a slice, or (day view) a gap between two slices.</summary>
public sealed partial class SliceRow : ObservableObject
{
    private readonly TimeZoneInfo _zone;

    private SliceRow(SliceInfo? info, DateTimeOffset start, DateTimeOffset? end, TimeZoneInfo zone, bool showDate)
    {
        _zone = zone;
        Info = info;
        Start = start;
        End = end;
        var localStart = TimeZoneInfo.ConvertTime(start, zone);
        DateText = showDate ? localStart.ToString("ddd, d MMM yyyy") : string.Empty;
        Brush = info is null ? Brushes.Transparent : TaskColors.For(info.Task.Id);
        Key = info is null
            ? $"gap|{start.ToUnixTimeSeconds()}|{end?.ToUnixTimeSeconds()}"
            : $"{info.Slice.Id}|{info.Slice.Start.ToUnixTimeSeconds()}|{info.Slice.End?.ToUnixTimeSeconds()}|{info.Task.Id}|{info.Task.Name}|{info.Phase.Name}|{info.Slice.Note}";
    }

    /// <summary>Identifies the row's content; rows with the same key need no rebuild.</summary>
    public string Key { get; }

    public SliceInfo? Info { get; }

    public bool IsGap => Info is null;

    public bool IsRunning => Info?.Slice.IsRunning == true;

    public DateTimeOffset Start { get; }

    public DateTimeOffset? End { get; }

    public string DateText { get; }

    public bool HasDate => DateText.Length > 0;

    public string TimeText => $"{Local(Start):HH:mm:ss} – {(End is { } e ? Local(e).ToString("HH:mm:ss") : "now")}";

    [ObservableProperty]
    public partial string DurationText { get; private set; } = string.Empty;

    public TimeSpan Duration { get; private set; }

    public string TaskName => Info?.Task.Name ?? "Untracked";

    public string PhaseText => Info is { Phase.IsDefault: false } i ? i.Phase.Name : string.Empty;

    public bool HasPhase => PhaseText.Length > 0;

    public string Note => Info?.Slice.Note ?? string.Empty;

    public bool HasNote => Note.Length > 0;

    public Brush Brush { get; }

    public static SliceRow ForSlice(SliceInfo info, DateTimeOffset now, TimeZoneInfo zone, bool showDate)
    {
        var row = new SliceRow(info, info.Slice.Start, info.Slice.End, zone, showDate);
        row.Refresh(now);
        return row;
    }

    public static SliceRow ForGap(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        var row = new SliceRow(null, start, end, zone, showDate: false);
        row.Refresh(end);
        return row;
    }

    /// <summary>Updates the duration (live for the running slice).</summary>
    public void Refresh(DateTimeOffset now)
    {
        Duration = (End ?? now) - Start;
        DurationText = Core.Duration.FormatHms(Duration);
    }

    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, _zone);
}

/// <summary>A colored block of the day timeline.</summary>
public sealed record TimelineSegment(long SliceId, DateTimeOffset Start, DateTimeOffset End, Brush Brush, string Title);

/// <summary>Stable task colors for the timeline and the slice cards.</summary>
public static class TaskColors
{
    private static readonly Brush[] Palette =
    [
        Make(0x00, 0x78, 0xD4), // blue
        Make(0x87, 0x64, 0xB8), // purple
        Make(0x00, 0x99, 0xA3), // teal
        Make(0xCA, 0x50, 0x10), // orange
        Make(0xE3, 0x00, 0x8C), // magenta
        Make(0x49, 0x82, 0x05), // green
        Make(0x98, 0x6F, 0x0B), // gold
        Make(0x5C, 0x6B, 0xC0), // indigo
    ];

    public static Brush For(long taskId) => Palette[(int)(taskId % Palette.Length)];

    private static SolidColorBrush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// The slices of one day across all tasks (day tab), or of one task (time slices tab), and the
/// corrections: add, edit, split, reassign, delete, fill a gap.
/// </summary>
public sealed partial class SlicesViewModel : ObservableObject
{
    /// <summary>Gaps shorter than this are not shown in the day view.</summary>
    private static readonly TimeSpan MinGap = TimeSpan.FromMinutes(1);

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private readonly DispatcherTimer _tick;
    private IReadOnlyList<SliceRow> _selection = [];
    private int _ticks;

    private SlicesViewModel(UnruhApp app, ChangeNotifier notifier, bool isDayView, TaskItem? task, DateOnly day)
    {
        _app = app;
        _notifier = notifier;
        IsDayView = isDayView;
        Task = task;
        Day = day;
        // the day reads like a diary (oldest first); a task's history shows the recent work first
        NewestFirst = app.Settings.GetBool(SortKey, fallback: !isDayView);
        _sortLoaded = true;
        _notifier.Changed += (_, _) => Reload();
        _tick = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher.CurrentDispatcher);
        _tick.Start();
        Reload();
    }

    public static SlicesViewModel ForDay(UnruhApp app, ChangeNotifier notifier, DateOnly day)
        => new(app, notifier, isDayView: true, task: null, day);

    public static SlicesViewModel ForTask(UnruhApp app, ChangeNotifier notifier, TaskItem? task)
        => new(app, notifier, isDayView: false, task, DateOnly.FromDateTime(DateTime.Today));

    public ObservableCollection<SliceRow> Rows { get; } = [];

    private string SortKey => IsDayView ? "day.newestFirst" : "slices.newestFirst";

    /// <summary>Sort order of the list by time (remembered per tab); gaps stay between their slices.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText), nameof(SortGlyph))]
    public partial bool NewestFirst { get; set; }

    private readonly bool _sortLoaded;

    partial void OnNewestFirstChanged(bool value)
    {
        if (!_sortLoaded)
        {
            return; // read from the settings in the constructor
        }

        _app.Settings.SetBool(SortKey, value);
        Reload();
    }

    public string SortText => NewestFirst ? "Newest first" : "Oldest first";

    /// <summary>Segoe Fluent icon: arrow down (newest first) or up (oldest first).</summary>
    public string SortGlyph => NewestFirst ? "\uE74B" : "\uE74A";

    [RelayCommand]
    private void ToggleSort() => NewestFirst = !NewestFirst;

    public bool IsDayView { get; }

    public bool IsTaskView => !IsDayView;

    /// <summary>The task of the time slices tab; null in the day view or if no task is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(HasTask))]
    public partial TaskItem? Task { get; private set; }

    public bool HasTask => Task is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading), nameof(IsToday))]
    public partial DateOnly Day { get; set; }

    public bool IsToday => Day == LocalToday();

    public string Heading => IsDayView
        ? Day.ToString("dddd, d MMMM yyyy")
        : Task?.Name ?? "No task selected";

    [ObservableProperty]
    public partial string TrackedText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string GapsText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string CountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TimelineSegment> Segments { get; private set; } = [];

    /// <summary>Local midnight of the day shown (timeline).</summary>
    [ObservableProperty]
    public partial DateTimeOffset DayStart { get; private set; }

    /// <summary>The current time if the day shown is today, else null (timeline "now" marker).</summary>
    [ObservableProperty]
    public partial DateTimeOffset? TimelineNow { get; private set; }

    [ObservableProperty]
    public partial long? SelectedSliceId { get; private set; }

    /// <summary>Asks the view to re-select these rows after a rebuild.</summary>
    public event EventHandler<IReadOnlyList<SliceRow>>? SelectionRestore;

    /// <summary>Shows the slices of another task (time slices tab).</summary>
    public void ShowTask(TaskItem? task)
    {
        if (IsDayView || Task?.Id == task?.Id && Task?.Name == task?.Name)
        {
            return;
        }

        Task = task;
        Reload();
    }

    public void SetSelection(IReadOnlyList<SliceRow> rows)
    {
        _selection = rows;
        SelectedSliceId = rows is [{ Info: { } info }] ? info.Slice.Id : null;
        EditCommand.NotifyCanExecuteChanged();
        SplitCommand.NotifyCanExecuteChanged();
        ReassignCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Selects the slice clicked in the timeline.</summary>
    public void SelectSlice(long sliceId)
    {
        var row = Rows.FirstOrDefault(r => r.Info?.Slice.Id == sliceId);
        if (row is not null)
        {
            SelectionRestore?.Invoke(this, [row]);
        }
    }

    partial void OnDayChanged(DateOnly value) => Reload();

    private void Tick()
    {
        var now = _app.Clock.GetUtcNow();
        // Reload every 5 s to pick up changes from the command line; in between only the running slice ticks.
        if (++_ticks % 5 == 0)
        {
            Reload();
            return;
        }

        var running = Rows.FirstOrDefault(r => r.IsRunning);
        if (running is null)
        {
            return;
        }

        running.Refresh(now);
        UpdateTotals(now);
    }

    public void Reload()
    {
        var now = _app.Clock.GetUtcNow();
        var zone = _app.Clock.LocalTimeZone;
        var rows = new List<SliceRow>();

        if (IsDayView)
        {
            var (from, to) = _app.Slices.DayRange(Day);
            DateTimeOffset? previousEnd = null;
            foreach (var s in _app.Slices.Between(from, to))
            {
                if (previousEnd is { } pe && s.Slice.Start - pe >= MinGap)
                {
                    rows.Add(SliceRow.ForGap(pe, s.Slice.Start, zone));
                }

                rows.Add(SliceRow.ForSlice(s, now, zone, showDate: false));
                previousEnd = s.Slice.End ?? now;
            }

            OnPropertyChanged(nameof(IsToday));
        }
        else if (Task is { } task)
        {
            try
            {
                Task = _app.Tasks.Get(task.Id);
            }
            catch (UnruhException)
            {
                Task = null; // deleted or merged away
            }

            if (Task is not null)
            {
                rows.AddRange(_app.Slices.OfTask(Task.Id).Select(s => SliceRow.ForSlice(s, now, zone, showDate: true)));
            }
        }

        if (NewestFirst)
        {
            rows.Reverse(); // rows are built oldest first; a gap stays between its two slices
        }

        if (!rows.Select(r => r.Key).SequenceEqual(Rows.Select(r => r.Key)))
        {
            var selectedIds = _selection.Select(r => r.Key).ToHashSet();
            Rows.Clear();
            foreach (var row in rows)
            {
                Rows.Add(row);
            }

            SelectionRestore?.Invoke(this, Rows.Where(r => selectedIds.Contains(r.Key)).ToList());
        }
        else
        {
            foreach (var row in Rows)
            {
                row.Refresh(now);
            }
        }

        IsEmpty = !Rows.Any(r => !r.IsGap);
        UpdateTotals(now);
    }

    private void UpdateTotals(DateTimeOffset now)
    {
        var slices = Rows.Where(r => !r.IsGap).ToList();
        TimeSpan tracked;
        if (IsDayView)
        {
            var (from, to) = _app.Slices.DayRange(Day);
            DayStart = from;
            TimelineNow = now >= from && now < to ? now : null;
            tracked = slices.Aggregate(TimeSpan.Zero, (sum, r) => sum + (Min(r.End ?? now, to) - Max(r.Start, from)));
            Segments = slices
                .Select(r => new TimelineSegment(r.Info!.Slice.Id, r.Start, r.End ?? now, r.Brush, $"{r.TaskName}\n{r.TimeText}  ({r.DurationText})"))
                .ToList();
        }
        else
        {
            tracked = slices.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration);
        }

        var gaps = Rows.Where(r => r.IsGap).Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration);
        TrackedText = Duration.FormatHms(tracked);
        GapsText = Duration.FormatHms(gaps);
        CountText = slices.Count.ToString();
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private DateOnly LocalToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_app.Clock.GetUtcNow(), _app.Clock.LocalTimeZone).Date);

    // ---- navigation (day view) ---------------------------------------------------------

    [RelayCommand]
    private void PreviousDay() => Day = Day.AddDays(-1);

    [RelayCommand]
    private void NextDay() => Day = Day.AddDays(1);

    [RelayCommand]
    private void Today() => Day = LocalToday();

    // ---- commands ------------------------------------------------------------------------

    private bool SingleSlice() => _selection is [{ IsGap: false }];

    private bool SingleSliceOrGap() => _selection.Count == 1;

    private bool AnySlices() => _selection.Count > 0 && _selection.All(r => !r.IsGap);

    [RelayCommand]
    private void Add()
    {
        var day = IsDayView ? Day : LocalToday();
        OpenSliceDialog(null, Task, day, null, null);
    }

    /// <summary>Edits the selected slice, or fills the selected gap with a new slice.</summary>
    [RelayCommand(CanExecute = nameof(SingleSliceOrGap))]
    private void Edit()
    {
        if (_selection is [var row])
        {
            Open(row);
        }
    }

    [RelayCommand]
    private void FillGap(SliceRow? row)
    {
        if (row is { IsGap: true })
        {
            Open(row);
        }
    }

    private void Open(SliceRow row)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(row.Start, _app.Clock.LocalTimeZone).Date);
        OpenSliceDialog(row.Info, row.Info?.Task, day, row.Start, row.End);
    }

    [RelayCommand(CanExecute = nameof(SingleSlice))]
    private void Split()
    {
        if (_selection is not [{ Info: { } info } row])
        {
            return;
        }

        if (row.Duration < TimeSpan.FromSeconds(2))
        {
            MessageBox.Show(Owner!, $"This slice is only {Duration.FormatHms(row.Duration)} long and cannot be split. Use Reassign to move it to another task, or Delete.",
                "Split time slice", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SplitDialog(_app, info, TaskChoices.Load(_app)) { Owner = Owner };
        if (dialog.ShowDialog() == true)
        {
            _notifier.Notify();
        }
    }

    [RelayCommand(CanExecute = nameof(AnySlices))]
    private void Reassign()
    {
        var ids = _selection.Where(r => r.Info is not null).Select(r => r.Info!.Slice.Id).ToList();
        var task = ChooserDialog.ChooseTask(
            Owner,
            "Reassign time slices",
            ids.Count == 1 ? "Move this slice to task:" : $"Move these {ids.Count} slices to task:",
            TaskChoices.Load(_app),
            _app);
        if (task is not null)
        {
            Run(() => _app.Slices.Reassign(ids, task));
        }
    }

    [RelayCommand(CanExecute = nameof(AnySlices))]
    private void Delete()
    {
        var rows = _selection.Where(r => r.Info is not null).ToList();
        var total = rows.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Duration);
        var text = rows.Count == 1
            ? $"Delete this slice of '{rows[0].TaskName}' ({rows[0].TimeText}, {Duration.FormatHms(total)})?"
            : $"Delete these {rows.Count} slices ({Duration.FormatHms(total)} in total)?";
        if (rows.Any(r => r.IsRunning))
        {
            text += "\n\nThe running slice is among them; tracking stops.";
        }

        if (MessageBox.Show(Owner!, text, "Delete time slices", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
        {
            Run(() => _app.Slices.Delete(rows.Select(r => r.Info!.Slice.Id)));
        }
    }

    // ---- helpers -------------------------------------------------------------------------

    private static Window? Owner => Application.Current?.MainWindow;

    private void OpenSliceDialog(SliceInfo? existing, TaskItem? task, DateOnly day, DateTimeOffset? start, DateTimeOffset? end)
    {
        var dialog = new SliceDialog(_app, existing, task, day, start, end, TaskChoices.Load(_app, include: task)) { Owner = Owner };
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
            MessageBox.Show(Owner!, ex.Message, "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _notifier.Notify();
    }
}
