using CommunityToolkit.Mvvm.ComponentModel;
using UnruhTime.Core;

namespace UnruhTime.App.ViewModels;

/// <summary>One line of the task list.</summary>
public sealed partial class TaskRow : ObservableObject
{
    private TimeSpan _actual;

    public TaskRow(TaskItem task, TimeSpan actual, bool isRunning, string tagsText = "")
    {
        Task = task;
        Update(task, actual, isRunning, tagsText);
    }

    public long Id => Task.Id;

    [ObservableProperty]
    public partial TaskItem Task { get; private set; }

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    public string Name => Task.Name;

    public string? Description => Task.Description;

    public bool IsDone => Task.State != TaskState.Open;

    public string StatusText => Task.State.ToString().ToLowerInvariant();

    /// <summary>"1:30 / 2:00" for a planned task, else just the actual time.</summary>
    public string TimeText => Task.Planned is { } p ? $"{ActualText} / {Duration.FormatHmDisplay(p)}" : ActualText;

    /// <summary>"+0:12" when over plan, else empty.</summary>
    public string OverText => IsOver ? DiffText : string.Empty;

    /// <summary>Tooltip of the time column: actual, planned and the difference.</summary>
    public string TimeToolTip => Task.Planned is { } p
        ? $"Actual {ActualText} of planned {Duration.FormatHmDisplay(p)} ({DiffText})"
        : $"Actual {ActualText}, no plan";

    public string PlannedText => Task.Planned is { } p ? Duration.FormatHmDisplay(p) : "–";

    public string ActualText => Duration.FormatHmDisplay(_actual);

    public string DiffText => Task.Planned is { } p ? Signed(_actual - p) : string.Empty;

    public bool IsOver => Task.Planned is { } p && _actual > p;

    /// <summary>0–100 for the progress bar (capped); 0 for unplanned tasks.</summary>
    public double Progress => Task.Planned is { } p && p > TimeSpan.Zero ? Math.Min(100, _actual / p * 100) : 0;

    public bool HasPlan => Task.Planned is not null;

    public TimeSpan Actual => _actual;

    /// <summary>"#client-x #steuer", empty if the task has no tags.</summary>
    public string TagsText { get; private set; } = string.Empty;

    public void Update(TaskItem task, TimeSpan actual, bool isRunning, string tagsText = "")
    {
        TagsText = tagsText;
        Task = task;
        IsRunning = isRunning;
        _actual = actual;
        OnPropertyChanged(string.Empty); // refresh all derived properties
    }

    /// <summary>Updates only the actual time (live ticking of the running task).</summary>
    public void SetActual(TimeSpan actual)
    {
        if (actual == _actual)
        {
            return;
        }

        _actual = actual;
        OnPropertyChanged(nameof(ActualText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(OverText));
        OnPropertyChanged(nameof(TimeToolTip));
        OnPropertyChanged(nameof(DiffText));
        OnPropertyChanged(nameof(IsOver));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(Actual));
    }

    private static string Signed(TimeSpan value)
        => value > TimeSpan.Zero ? "+" + Duration.FormatHmDisplay(value) : Duration.FormatHmDisplay(value);
}
