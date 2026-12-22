using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>The running slice together with its task and phase.</summary>
public sealed record RunningSlice(TimeSlice Slice, TaskItem Task, Phase Phase);

/// <summary>Setting key and default of resuming a slice that ended moments ago.</summary>
public static class ResumeSettings
{
    /// <summary>Largest gap, in seconds, after which starting the same task continues its last slice (0 = never).</summary>
    public const string GapKey = "tracking.resumeGapSeconds";

    public static readonly TimeSpan DefaultGap = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(10);

    /// <summary>Parses a gap in seconds (0–600).</summary>
    public static TimeSpan ParseGap(string text)
    {
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            || seconds < 0 || seconds > MaxGap.TotalSeconds)
        {
            throw new UnruhException($"'{text}' is not a valid gap. Use whole seconds between 0 and {MaxGap.TotalSeconds}.");
        }

        return TimeSpan.FromSeconds(seconds);
    }
}

/// <summary>Starting, stopping and switching the timer. At most one slice runs at a time.</summary>
public sealed class TrackingService(UnruhDatabase db, TimeProvider clock)
{
    public RunningSlice? GetRunning()
    {
        using var s = db.Session();
        return GetRunning(s);
    }

    /// <summary>
    /// The largest gap after which starting a task continues its slice that just ended instead of
    /// beginning a new one (zero = never).
    /// </summary>
    public TimeSpan ResumeGap
    {
        get
        {
            using var s = db.Session();
            return GetResumeGap(s);
        }
    }

    /// <summary>
    /// Starts tracking a task, at <paramref name="at"/> (retroactive switch) or now. A running slice
    /// of another task is cut at the same instant. Starting a done task reopens it. If the slice
    /// just before is of the same task and ended no more than <see cref="ResumeGap"/> earlier, it
    /// is continued instead of beginning a new one (the gap counts as worked).
    /// </summary>
    public TimeSlice Start(TaskRef taskRef, DateTimeOffset? at = null)
    {
        var now = clock.Now();
        var start = at is { } a ? Truncate(a) : now;
        if (start > now)
        {
            throw new UnruhException("The start time must not be in the future.");
        }

        using var s = db.Session();
        var task = TaskService.Resolve(s, taskRef, now);
        var taskId = task.Id;
        var running = GetRunningSlice(s);

        if (running is not null && running.TaskId == taskId)
        {
            if (start < running.Start)
            {
                EnsureNoOverlap(s, start, running.Start, excludeId: running.Id);
                s.Exec("UPDATE time_entry SET start_utc = @start WHERE id = @id", ("@start", ToUnix(start)), ("@id", running.Id));
                running = running with { Start = start };
            }

            s.Commit();
            return running;
        }

        if (running is not null)
        {
            CutRunning(s, running, start);
        }

        EnsureNoOverlap(s, start, null, excludeId: null);
        if (task.State != TaskState.Open)
        {
            s.Exec("UPDATE task SET status = 'open' WHERE id = @id", ("@id", taskId));
        }

        if (ResumablePrevious(s, taskId, start) is { } previous)
        {
            s.Exec("UPDATE time_entry SET end_utc = NULL WHERE id = @id", ("@id", previous.Id));
            s.Commit();
            return previous with { End = null };
        }

        var id = s.Insert(
            "INSERT INTO time_entry (task_id, start_utc, end_utc, note) VALUES (@task, @start, NULL, NULL)",
            ("@task", taskId), ("@start", ToUnix(start)));
        s.Commit();
        return new TimeSlice(id, taskId, start, null, null);
    }

    /// <summary>Stops the running slice at <paramref name="at"/> or now. Returns the stopped slice, or null if nothing was running.</summary>
    public TimeSlice? Stop(DateTimeOffset? at = null)
    {
        var now = clock.Now();
        var end = at is { } a ? Truncate(a) : now;
        if (end > now)
        {
            throw new UnruhException("The stop time must not be in the future.");
        }

        using var s = db.Session();
        var running = GetRunningSlice(s);
        if (running is null)
        {
            return null;
        }

        CutRunning(s, running, end);
        s.Commit();
        return running with { End = end };
    }

    public IReadOnlyList<TimeSlice> SlicesOfPhase(long phaseId)
    {
        using var s = db.Session();
        return s.Query(
            $"""
            SELECT {string.Join(", ", SliceColumns.Split(", ").Select(c => "e." + c))}
            FROM time_entry e JOIN task t ON t.id = e.task_id
            WHERE t.phase_id = @phase
            ORDER BY e.start_utc
            """,
            Mapping.Slice,
            ("@phase", phaseId));
    }

    /// <summary>The most recently started slice (running or not) with its task and phase, or null if nothing was ever tracked.</summary>
    public RunningSlice? GetLast()
    {
        using var s = db.Session();
        return GetLast(s);
    }

    internal static RunningSlice? GetLast(DbSession s)
    {
        if (s.QuerySingle($"SELECT {SliceColumns} FROM time_entry ORDER BY start_utc DESC LIMIT 1", Mapping.Slice) is not { } slice)
        {
            return null;
        }

        var task = TaskService.Get(s, slice.TaskId);
        return new RunningSlice(slice, task, PhaseService.Get(s, task.PhaseId));
    }

    /// <summary>Time tracked for a task within [from, to); slices are clipped to the range, a running slice counts up to now.</summary>
    public TimeSpan TotalForTask(long taskId, DateTimeOffset from, DateTimeOffset to)
    {
        var now = clock.Now();
        using var s = db.Session();
        var seconds = s.Scalar(
            """
            SELECT COALESCE(SUM(MIN(COALESCE(end_utc, @now), @to) - MAX(start_utc, @from)), 0)
            FROM time_entry
            WHERE task_id = @task AND start_utc < @to AND COALESCE(end_utc, @now) > @from
            """,
            ("@task", taskId), ("@from", ToUnix(from)), ("@to", ToUnix(to)), ("@now", ToUnix(now)));
        return TimeSpan.FromSeconds(Math.Max(0, Convert.ToInt64(seconds)));
    }

    /// <summary>Time tracked for a task today (local day of the clock's time zone).</summary>
    public TimeSpan TodayForTask(long taskId)
    {
        var localNow = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone);
        var start = new DateTimeOffset(localNow.Date, clock.LocalTimeZone.GetUtcOffset(localNow.Date));
        var end = new DateTimeOffset(localNow.Date.AddDays(1), clock.LocalTimeZone.GetUtcOffset(localNow.Date.AddDays(1)));
        return TotalForTask(taskId, start, end);
    }

    /// <summary>The slice that ended last at or before <paramref name="start"/>, if it is of the task and ended within the resume gap.</summary>
    private static TimeSlice? ResumablePrevious(DbSession s, long taskId, DateTimeOffset start)
    {
        var gap = GetResumeGap(s);
        if (gap <= TimeSpan.Zero)
        {
            return null;
        }

        var previous = s.QuerySingle(
            $"SELECT {SliceColumns} FROM time_entry WHERE end_utc IS NOT NULL AND end_utc <= @start ORDER BY end_utc DESC LIMIT 1",
            Mapping.Slice,
            ("@start", ToUnix(start)));
        return previous is { End: { } end } && previous.TaskId == taskId && start - end <= gap ? previous : null;
    }

    internal static TimeSpan GetResumeGap(DbSession s)
        => s.Scalar("SELECT value FROM setting WHERE key = @key", ("@key", ResumeSettings.GapKey)) is string v
           && int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(Math.Clamp(seconds, 0, (int)ResumeSettings.MaxGap.TotalSeconds))
            : ResumeSettings.DefaultGap;

    internal static TimeSlice? GetRunningSlice(DbSession s)
        => s.QuerySingle($"SELECT {SliceColumns} FROM time_entry WHERE end_utc IS NULL", Mapping.Slice);

    internal static RunningSlice? GetRunning(DbSession s)
    {
        if (GetRunningSlice(s) is not { } slice)
        {
            return null;
        }

        var task = TaskService.Get(s, slice.TaskId);
        return new RunningSlice(slice, task, PhaseService.Get(s, task.PhaseId));
    }

    /// <summary>Ends the running slice at <paramref name="end"/>; a slice that would have zero length is deleted.</summary>
    private static void CutRunning(DbSession s, TimeSlice running, DateTimeOffset end)
    {
        if (end < running.Start)
        {
            throw new UnruhException(
                $"The time must not be before the running slice started ({running.Start.ToLocalTime():yyyy-MM-dd HH:mm}).");
        }

        if (end == running.Start)
        {
            s.Exec("DELETE FROM time_entry WHERE id = @id", ("@id", running.Id));
        }
        else
        {
            s.Exec("UPDATE time_entry SET end_utc = @end WHERE id = @id", ("@end", ToUnix(end)), ("@id", running.Id));
        }
    }

    /// <summary>Rejects a period [start, end) (end null = open) that overlaps an existing slice.</summary>
    internal static void EnsureNoOverlap(DbSession s, DateTimeOffset start, DateTimeOffset? end, long? excludeId)
    {
        var conflict = s.QuerySingle(
            $"""
            SELECT {SliceColumns} FROM time_entry
            WHERE id <> @exclude
              AND start_utc < @end
              AND COALESCE(end_utc, 9223372036854775807) > @start
            ORDER BY start_utc LIMIT 1
            """,
            Mapping.Slice,
            ("@exclude", excludeId ?? -1),
            ("@start", ToUnix(start)),
            ("@end", end is { } e ? ToUnix(e) : long.MaxValue));

        if (conflict is not null)
        {
            var task = TaskService.Get(s, conflict.TaskId);
            var until = conflict.End is { } ce ? ce.ToLocalTime().ToString("HH:mm") : "now";
            throw new UnruhException(
                $"The time overlaps a slice of '{task.Name}' ({conflict.Start.ToLocalTime():yyyy-MM-dd HH:mm}–{until}).");
        }
    }
}
