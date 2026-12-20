using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using UnruhTime.App.Shell;
using UnruhTime.App.Views;
using UnruhTime.Core;
using UnruhTime.Core.Services;

namespace UnruhTime.App.ViewModels;

/// <summary>A tag in the list of the Tags tab; ticking it shows it in the chart.</summary>
public sealed partial class TagRow(TagSummary summary) : ObservableObject
{
    public Tag Tag { get; private set; } = summary.Tag;

    public long Id => Tag.Id;

    public string Name => Tag.Name;

    public bool IsArchived => Tag.Archived;

    public string Info { get; private set; } = Describe(summary);

    /// <summary>The colour slot of the chart while the tag is ticked; -1 otherwise.</summary>
    [ObservableProperty]
    public partial int Slot { get; set; } = -1;

    public bool IsShown => Slot >= 0;

    partial void OnSlotChanged(int value) => OnPropertyChanged(nameof(IsShown));

    public void Update(TagSummary s)
    {
        Tag = s.Tag;
        Info = Describe(s);
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsArchived));
        OnPropertyChanged(nameof(Info));
    }

    private static string Describe(TagSummary s)
        => $"{s.TaskCount} task{(s.TaskCount == 1 ? "" : "s")} · {Duration.FormatHmDisplay(s.Tracked)}"
           + (s.Tag.Archived ? " · archived" : string.Empty);
}

/// <summary>A line of the task breakdown: a task of a ticked tag, or the subtotal of its phase.</summary>
public sealed record TagTaskLine(string Phase, string Task, string Tags, string InPeriod, string Total, bool IsSubtotal);

/// <summary>The "by tag" view of the Report tab: manage tags, see their time per week and which tasks of which phases they cover.</summary>
public sealed partial class TagsViewModel : ObservableObject
{
    private const string WeeksKey = "tags.weeks";
    private const string ShownKey = "tags.shown";

    private readonly UnruhApp _app;
    private readonly ChangeNotifier _notifier;
    private bool _loading;
    private bool _loaded;

    public TagsViewModel(UnruhApp app, ChangeNotifier notifier)
    {
        _app = app;
        _notifier = notifier;
        Weeks = app.Settings.GetDouble(WeeksKey) is { } stored && WeekChoices.Contains((int)stored) ? (int)stored : 8;
        notifier.Changed += (_, _) => Reload();
        Reload();
    }

    public int[] WeekChoices { get; } = [4, 8, 12, 26];

    public ObservableCollection<TagRow> Rows { get; } = [];

    /// <summary>Raised after the chart data changed.</summary>
    public event EventHandler? ChartChanged;

    [ObservableProperty]
    public partial int Weeks { get; set; }

    [ObservableProperty]
    public partial bool ShowArchived { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string Hint { get; private set; } = string.Empty;

    /// <summary>Week labels (first day of each week) and series of the ticked tags.</summary>
    public IReadOnlyList<string> WeekLabels { get; private set; } = [];

    public IReadOnlyList<WeekSeries> Series { get; private set; } = [];

    /// <summary>Rows of the table below the chart: week, one column per series, no tag, total.</summary>
    public IReadOnlyList<string[]> Table { get; private set; } = [];

    public IReadOnlyList<string> TableHeaders { get; private set; } = [];

    /// <summary>Tasks of the ticked tags, grouped by phase with a subtotal per phase.</summary>
    public IReadOnlyList<TagTaskLine> TaskLines { get; private set; } = [];

    /// <summary>Heading of the "last N weeks" column of <see cref="TaskLines"/>.</summary>
    public string PeriodHeader => $"Last {Weeks} weeks";

    partial void OnWeeksChanged(int value)
    {
        _app.Settings.SetDouble(WeeksKey, value);
        if (!_loading)
        {
            Reload();
        }
    }

    partial void OnShowArchivedChanged(bool value) => Reload();

    public void Reload()
    {
        _loading = true;
        try
        {
            var shown = _loaded
                ? Rows.Where(r => r.IsShown).ToDictionary(r => r.Id, r => r.Slot)
                : StoredSelection();
            var summaries = _app.Tags.Summaries()
                .Where(s => ShowArchived || !s.Tag.Archived)
                .OrderByDescending(s => s.Tracked)
                .ThenBy(s => s.Tag.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // keep existing rows (and their ticks) in place
            var byId = Rows.ToDictionary(r => r.Id);
            var droppedShown = false;
            for (var i = Rows.Count - 1; i >= 0; i--)
            {
                if (summaries.All(s => s.Tag.Id != Rows[i].Id))
                {
                    droppedShown |= Rows[i].IsShown;
                    Rows.RemoveAt(i);
                }
            }

            if (droppedShown)
            {
                SaveSelection(); // a hidden (archived or deleted) tag leaves the chart too
            }

            foreach (var summary in summaries)
            {
                if (byId.TryGetValue(summary.Tag.Id, out var row) && Rows.Contains(row))
                {
                    row.Update(summary);
                }
                else
                {
                    Rows.Add(new TagRow(summary));
                }
            }

            if (!_loaded)
            {
                _loaded = true;
                var firstTime = shown.Count == 0 && _app.Settings.Get(ShownKey) is null;
                foreach (var row in Rows)
                {
                    if (shown.TryGetValue(row.Id, out var slot))
                    {
                        row.Slot = slot;
                    }
                }

                if (firstTime)
                {
                    foreach (var row in Rows.Take(3)) // the busiest tags to start with
                    {
                        Show(row);
                    }
                }
            }

            IsEmpty = Rows.Count == 0;
            Hint = IsEmpty
                ? "No tags yet. Add tags when you create or edit a task, e.g. #client-x."
                : string.Empty;
        }
        finally
        {
            _loading = false;
        }

        RebuildChart();
    }

    /// <summary>Ticks or unticks a tag in the chart. The colour slot stays with the tag while it is shown.</summary>
    public void SetShown(TagRow row, bool shown)
    {
        if (shown == row.IsShown)
        {
            return;
        }

        if (shown && !Show(row))
        {
            Hint = $"At most {WeekChart.SlotCount} tags fit in the chart; untick one first.";
            OnPropertyChanged(nameof(Rows));
            return;
        }

        if (!shown)
        {
            row.Slot = -1;
        }

        SaveSelection();
        RebuildChart();
    }

    private bool Show(TagRow row)
    {
        var used = Rows.Where(r => r.IsShown).Select(r => r.Slot).ToHashSet();
        var free = Enumerable.Range(0, WeekChart.SlotCount).FirstOrDefault(s => !used.Contains(s), -1);
        if (free < 0)
        {
            return false;
        }

        row.Slot = free;
        return true;
    }

    private Dictionary<long, int> StoredSelection()
    {
        var result = new Dictionary<long, int>();
        if (_app.Settings.Get(ShownKey) is not { } text)
        {
            return result;
        }

        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split(':');
            if (pair.Length == 2 && long.TryParse(pair[0], out var id) && int.TryParse(pair[1], out var slot))
            {
                result[id] = slot;
            }
        }

        return result;
    }

    private void SaveSelection()
        => _app.Settings.Set(ShownKey, string.Join(',', Rows.Where(r => r.IsShown).Select(r => $"{r.Id}:{r.Slot}")));

    private void RebuildChart()
    {
        var shown = Rows.Where(r => r.IsShown).OrderBy(r => r.Slot).ToList();
        var report = _app.Tags.Weekly(shown.Select(r => r.Id).ToList(), Weeks);
        WeekLabels = report.Weeks.Select(w => w.ToString("d MMM")).ToList();
        Series = shown
            .Select(r => new WeekSeries(
                r.Name,
                r.Slot,
                report.Series.First(s => s.Tag.Id == r.Id).PerWeek.Select(t => t.TotalHours).ToList()))
            .ToList();

        TableHeaders = ["Week of", .. shown.Select(r => "#" + r.Name), "No tag", "All"];
        Table = report.Weeks.Select((week, i) => new[] { week.ToString("yyyy-MM-dd") }
            .Concat(report.Series.Select(s => Cell(s.PerWeek[i])))
            .Append(Cell(report.Untagged[i]))
            .Append(Cell(report.Total[i]))
            .ToArray()).ToList();

        var lines = new List<TagTaskLine>();
        var tasks = _app.Tags.TasksOf(shown.Select(r => r.Id).ToList(), Weeks);
        foreach (var group in tasks
                     .GroupBy(t => t.Phase)
                     .OrderBy(g => g.Key.IsDefault ? 1 : 0)
                     .ThenBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var t in group.OrderByDescending(t => t.Total).ThenBy(t => t.Task.Name, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add(new TagTaskLine(
                    group.Key.Name,
                    t.Task.Name,
                    string.Join(' ', t.Tags.Select(g => "#" + g.Name)),
                    Cell(t.InPeriod),
                    Cell(t.Total),
                    IsSubtotal: false));
            }

            lines.Add(new TagTaskLine(
                group.Key.Name,
                $"{group.Count()} task{(group.Count() == 1 ? "" : "s")}",
                string.Empty,
                Cell(group.Aggregate(TimeSpan.Zero, (a, t) => a + t.InPeriod)),
                Cell(group.Aggregate(TimeSpan.Zero, (a, t) => a + t.Total)),
                IsSubtotal: true));
        }

        TaskLines = lines;
        OnPropertyChanged(nameof(TaskLines));
        OnPropertyChanged(nameof(PeriodHeader));
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Cell(TimeSpan value) => value == TimeSpan.Zero ? "–" : Duration.FormatHmDisplay(value);

    // ---- managing tags -------------------------------------------------------------------

    /// <summary>Renames a tag; if the new name belongs to another tag, offers to merge the two.</summary>
    [RelayCommand]
    private void Rename(TagRow? row)
    {
        if (row is null || PhaseDialog.ShowRename(Owner, row.Name, "Rename tag", "Tag name (one word, without #)") is not { } entered)
        {
            return;
        }

        Run(() =>
        {
            var name = TagService.NormalizeName(entered);

            if (_app.Tags.Find(name) is { } other && other.Id != row.Id)
            {
                var answer = MessageBox.Show(
                    Owner!,
                    $"A tag '{other.Name}' already exists.\n\nMerge '{row.Name}' into '{other.Name}'? "
                    + $"All tasks of '{row.Name}' get '{other.Name}' instead, and '{row.Name}' is removed.",
                    "Merge tags",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question,
                    MessageBoxResult.Cancel);
                if (answer == MessageBoxResult.OK)
                {
                    var wasShown = row.IsShown;
                    _app.Tags.Merge(row.Id, other.Id);
                    if (wasShown && Rows.FirstOrDefault(r => r.Id == other.Id) is { IsShown: false } target)
                    {
                        target.Slot = row.Slot;
                    }

                    SaveSelection();
                }

                return;
            }

            _app.Tags.Rename(row.Id, name);
        });
    }

    /// <summary>Merges the tag into another existing tag chosen in a dialog.</summary>
    [RelayCommand]
    private void MergeInto(TagRow? row)
    {
        if (row is null)
        {
            return;
        }

        var others = _app.Tags.List().Where(t => t.Id != row.Id).ToList();
        if (others.Count == 0)
        {
            MessageBox.Show(Owner!, "There is no other tag to merge into.", "Merge tags", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var target = TagChooserDialog.Choose(
            Owner,
            $"Merge '#{row.Name}' into (its tasks get that tag instead, '#{row.Name}' is removed):",
            others);
        if (target is null)
        {
            return;
        }

        Run(() =>
        {
            var wasShown = row.IsShown;
            var slot = row.Slot;
            _app.Tags.Merge(row.Id, target.Id);
            if (wasShown && Rows.FirstOrDefault(r => r.Id == target.Id) is { IsShown: false } shownTarget)
            {
                shownTarget.Slot = slot;
            }

            SaveSelection();
        });
    }

    [RelayCommand]
    private void ToggleArchived(TagRow? row)
    {
        if (row is not null)
        {
            Run(() => _app.Tags.SetArchived(row.Id, !row.IsArchived));
        }
    }

    [RelayCommand]
    private void Delete(TagRow? row)
    {
        if (row is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            Owner!,
            $"Delete the tag '{row.Name}'?\n\nIt is taken off its tasks; the tasks and their time stay.",
            "Delete tag",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            Run(() => _app.Tags.Delete(row.Id));
            SaveSelection();
        }
    }

    // ---- export (same formats as "unruh tag stats") --------------------------------------

    /// <summary>Exports the hours per week of the ticked tags (all tags if none is ticked).</summary>
    [RelayCommand]
    private void ExportStats(string format)
    {
        var chosen = Rows.Where(r => r.IsShown).ToList();
        if (chosen.Count == 0)
        {
            chosen = Rows.ToList();
        }

        if (chosen.Count == 0)
        {
            MessageBox.Show(Owner!, "There are no tags to export yet.", "Unruh Time", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var fmt = format == "json" ? ExportFormat.Json : ExportFormat.Csv;
        var dialog = new SaveFileDialog
        {
            Title = "Export hours per tag and week",
            FileName = $"tags-last-{Weeks}-weeks.{format}",
            Filter = fmt == ExportFormat.Json ? "JSON (*.json)|*.json" : "CSV (*.csv)|*.csv",
            AddExtension = true,
        };
        if (dialog.ShowDialog(Owner) != true)
        {
            return;
        }

        try
        {
            var text = _app.Export.TagStats(chosen.Select(r => r.Id).ToList(), Weeks, fmt);
            File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnruhException)
        {
            MessageBox.Show(Owner!, ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static Window? Owner => Application.Current.MainWindow;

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
