using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>A time slice together with its task and phase.</summary>
public sealed record SliceInfo(TimeSlice Slice, TaskItem Task, Phase Phase);

/// <summary>
/// Viewing and correcting time slices: add, edit, delete, split and reassign. All changes keep the
/// rules: slices never overlap, never lie in the future, and at most one slice is running.
/// </summary>
public sealed class SliceService(UnruhDatabase db, TimeProvider clock)
{
    private static string SliceColumnsOf(string alias) => string.Join(", ", SliceColumns.Split(", ").Select(c => alias + "." + c));

    public SliceInfo Get(long sliceId)
    {
        using var s = db.Session();
        return Info(s, GetSlice(s, sliceId));
    }

    /// <summary>All slices of a task, oldest first.</summary>
    public IReadOnlyList<SliceInfo> OfTask(long taskId)
    {
        using var s = db.Session();
        var task = TaskService.Get(s, taskId);
        var phase = PhaseService.Get(s, task.PhaseId);
        return s.Query($"SELECT {SliceColumns} FROM time_entry WHERE task_id = @task ORDER BY start_utc", Mapping.Slice, ("@task", taskId))
            .Select(slice => new SliceInfo(slice, task, phase))
            .ToList();
    }

    /// <summary>All slices that overlap [from, to), oldest first (not clipped).</summary>
    public IReadOnlyList<SliceInfo> Between(DateTimeOffset from, DateTimeOffset to)
    {
        var now = clock.Now();
        using var s = db.Session();
        return s.Query(
                $"""
                SELECT {SliceColumnsOf("e")} FROM time_entry e
                WHERE e.start_utc < @to AND COALESCE(e.end_utc, @now) > @from
                ORDER BY e.start_utc
                """,
                Mapping.Slice,
                ("@from", ToUnix(from)), ("@to", ToUnix(to)), ("@now", ToUnix(now)))
            .Select(slice => Info(s, slice))
            .ToList();
    }

    /// <summary>The local day (in the clock's time zone) as a UTC range.</summary>
    public (DateTimeOffset From, DateTimeOffset To) DayRange(DateOnly day)
    {
        var zone = clock.LocalTimeZone;
        var start = day.ToDateTime(TimeOnly.MinValue);
        var end = start.AddDays(1);
        return (new DateTimeOffset(start, zone.GetUtcOffset(start)), new DateTimeOffset(end, zone.GetUtcOffset(end)));
    }

    /// <summary>Adds a finished slice (manual entry).</summary>
    public TimeSlice Add(TaskRef task, DateTimeOffset start, DateTimeOffset end, string? note = null)
    {
        start = Truncate(start);
        end = Truncate(end);
        using var s = db.Session();
        Validate(s, start, end, excludeId: null);
        var taskId = TaskService.Resolve(s, task, clock.Now()).Id;
        note = NormalizeNote(note);
        var id = s.Insert(
            "INSERT INTO time_entry (task_id, start_utc, end_utc, note) VALUES (@task, @start, @end, @note)",
            ("@task", taskId), ("@start", ToUnix(start)), ("@end", ToUnix(end)), ("@note", note));
        s.Commit();
        return new TimeSlice(id, taskId, start, end, note);
    }

    /// <summary>
    /// Changes start, end, note and optionally the task, in one transaction. <paramref name="end"/>
    /// may be null only for the running slice (it keeps running).
    /// </summary>
    public TimeSlice Update(long sliceId, DateTimeOffset start, DateTimeOffset? end, string? note, TaskRef? task = null)
    {
        start = Truncate(start);
        end = end is { } e ? Truncate(e) : null;
        using var s = db.Session();
        var slice = GetSlice(s, sliceId);
        if (end is null && !slice.IsRunning)
        {
            throw new UnruhException("Please enter an end time. Only the running slice can stay open.");
        }

        Validate(s, start, end, excludeId: sliceId);
        var taskId = task is null ? slice.TaskId : TaskService.Resolve(s, task, clock.Now()).Id;
        note = NormalizeNote(note);
        s.Exec(
            "UPDATE time_entry SET start_utc = @start, end_utc = @end, note = @note, task_id = @task WHERE id = @id",
            ("@start", ToUnix(start)), ("@end", end is { } en ? ToUnix(en) : null), ("@note", note), ("@task", taskId), ("@id", sliceId));
        MoveLogEntries(s, sliceId, taskId);
        s.Commit();
        return slice with { Start = start, End = end, Note = note, TaskId = taskId };
    }

    /// <summary>Deletes slices. Deleting the running slice stops tracking.</summary>
    public void Delete(IEnumerable<long> sliceIds)
    {
        using var s = db.Session();
        foreach (var id in sliceIds.Distinct())
        {
            GetSlice(s, id);
            s.Exec("DELETE FROM time_entry WHERE id = @id", ("@id", id));
        }

        s.Commit();
    }

    /// <summary>Moves slices to another task.</summary>
    public void Reassign(IEnumerable<long> sliceIds, TaskRef task)
    {
        using var s = db.Session();
        var taskId = TaskService.Resolve(s, task, clock.Now()).Id;
        foreach (var id in sliceIds.Distinct())
        {
            GetSlice(s, id);
            s.Exec("UPDATE time_entry SET task_id = @task WHERE id = @id", ("@task", taskId), ("@id", id));
            MoveLogEntries(s, id, taskId);
        }

        s.Commit();
    }

    /// <summary>
    /// Splits a slice at <paramref name="at"/> into [start, at) and [at, end). Optionally one of the
    /// parts goes to another task — the "forgot to switch" fix. A running slice stays running in its
    /// second part. Returns both parts.
    /// </summary>
    public (TimeSlice Before, TimeSlice After) Split(long sliceId, DateTimeOffset at, TaskRef? beforeTaskId = null, TaskRef? afterTaskId = null)
    {
        at = Truncate(at);
        var now = clock.Now();
        using var s = db.Session();
        var slice = GetSlice(s, sliceId);
        var end = slice.End ?? now;
        if (at <= slice.Start || at >= end)
        {
            throw new UnruhException(
                $"The split time must lie inside the slice ({Local(slice.Start):HH:mm}–{(slice.End is { } se ? Local(se).ToString("HH:mm") : "now")}).");
        }

        // Resolved one after the other: the same new name for both parts creates one task.
        var beforeTask = beforeTaskId is null ? slice.TaskId : TaskService.Resolve(s, beforeTaskId, now).Id;
        var afterTask = afterTaskId is null ? slice.TaskId : TaskService.Resolve(s, afterTaskId, now).Id;

        // The first part keeps the id; the second part (possibly running) is a new slice.
        s.Exec(
            "UPDATE time_entry SET end_utc = @at, task_id = @task WHERE id = @id",
            ("@at", ToUnix(at)), ("@task", beforeTask), ("@id", sliceId));
        var afterId = s.Insert(
            "INSERT INTO time_entry (task_id, start_utc, end_utc, note) VALUES (@task, @at, @end, @note)",
            ("@task", afterTask), ("@at", ToUnix(at)), ("@end", slice.End is { } e ? ToUnix(e) : null), ("@note", slice.Note));
        // log entries written after the split time go with the second part
        s.Exec(
            "UPDATE log_entry SET slice_id = @after WHERE slice_id = @id AND at_utc >= @at",
            ("@after", afterId), ("@id", sliceId), ("@at", ToUnix(at)));
        MoveLogEntries(s, sliceId, beforeTask);
        MoveLogEntries(s, afterId, afterTask);
        s.Commit();

        return (slice with { End = at, TaskId = beforeTask }, new TimeSlice(afterId, afterTask, at, slice.End, slice.Note));
    }

    /// <summary>The log entries written in a slice go with it when it moves to another task.</summary>
    private static void MoveLogEntries(DbSession s, long sliceId, long taskId)
        => s.Exec("UPDATE log_entry SET task_id = @task WHERE slice_id = @id", ("@task", taskId), ("@id", sliceId));

    private void Validate(DbSession s, DateTimeOffset start, DateTimeOffset? end, long? excludeId)
    {
        var now = clock.Now();
        if (start > now || end > now)
        {
            throw new UnruhException("Slices must not lie in the future.");
        }

        if (end is { } e && e <= start)
        {
            throw new UnruhException("The end must be after the start.");
        }

        TrackingService.EnsureNoOverlap(s, start, end, excludeId);
    }

    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, clock.LocalTimeZone);

    private static string? NormalizeNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static TimeSlice GetSlice(DbSession s, long id)
        => s.QuerySingle($"SELECT {SliceColumns} FROM time_entry WHERE id = @id", Mapping.Slice, ("@id", id))
           ?? throw new UnruhException("This time slice no longer exists.");

    private static SliceInfo Info(DbSession s, TimeSlice slice)
    {
        var task = TaskService.Get(s, slice.TaskId);
        return new SliceInfo(slice, task, PhaseService.Get(s, task.PhaseId));
    }
}
