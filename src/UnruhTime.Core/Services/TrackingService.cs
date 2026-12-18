using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>The running entry together with its task and phase.</summary>
public sealed record RunningEntry(TimeEntry Entry, TaskItem Task, Phase Phase);

/// <summary>Starting, stopping and switching the timer. At most one entry runs at a time.</summary>
public sealed class TrackingService(UnruhDatabase db, TimeProvider clock)
{
    public RunningEntry? GetRunning()
    {
        using var s = db.Session();
        return GetRunning(s);
    }

    /// <summary>
    /// Starts tracking a task, at <paramref name="at"/> (retroactive switch) or now. A running entry
    /// of another task is cut at the same instant. Starting a done task reopens it.
    /// </summary>
    public TimeEntry Start(long taskId, DateTimeOffset? at = null)
    {
        var now = clock.Now();
        var start = at is { } a ? Truncate(a) : now;
        if (start > now)
        {
            throw new UnruhException("The start time must not be in the future.");
        }

        using var s = db.Session();
        var task = TaskService.Get(s, taskId);
        var running = GetRunningEntry(s);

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

        var id = s.Insert(
            "INSERT INTO time_entry (task_id, start_utc, end_utc, note) VALUES (@task, @start, NULL, NULL)",
            ("@task", taskId), ("@start", ToUnix(start)));
        s.Commit();
        return new TimeEntry(id, taskId, start, null, null);
    }

    /// <summary>Stops the running entry at <paramref name="at"/> or now. Returns the stopped entry, or null if nothing was running.</summary>
    public TimeEntry? Stop(DateTimeOffset? at = null)
    {
        var now = clock.Now();
        var end = at is { } a ? Truncate(a) : now;
        if (end > now)
        {
            throw new UnruhException("The stop time must not be in the future.");
        }

        using var s = db.Session();
        var running = GetRunningEntry(s);
        if (running is null)
        {
            return null;
        }

        CutRunning(s, running, end);
        s.Commit();
        return running with { End = end };
    }

    public IReadOnlyList<TimeEntry> EntriesOfPhase(long phaseId)
    {
        using var s = db.Session();
        return s.Query(
            $"""
            SELECT {string.Join(", ", EntryColumns.Split(", ").Select(c => "e." + c))}
            FROM time_entry e JOIN task t ON t.id = e.task_id
            WHERE t.phase_id = @phase
            ORDER BY e.start_utc
            """,
            Mapping.Entry,
            ("@phase", phaseId));
    }

    internal static TimeEntry? GetRunningEntry(DbSession s)
        => s.QuerySingle($"SELECT {EntryColumns} FROM time_entry WHERE end_utc IS NULL", Mapping.Entry);

    internal static RunningEntry? GetRunning(DbSession s)
    {
        if (GetRunningEntry(s) is not { } entry)
        {
            return null;
        }

        var task = TaskService.Get(s, entry.TaskId);
        return new RunningEntry(entry, task, PhaseService.Get(s, task.PhaseId));
    }

    /// <summary>Ends the running entry at <paramref name="end"/>; an entry that would have zero length is deleted.</summary>
    private static void CutRunning(DbSession s, TimeEntry running, DateTimeOffset end)
    {
        if (end < running.Start)
        {
            throw new UnruhException(
                $"The time must not be before the running entry started ({running.Start.ToLocalTime():yyyy-MM-dd HH:mm}).");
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

    /// <summary>Rejects a period [start, end) (end null = open) that overlaps an existing entry.</summary>
    internal static void EnsureNoOverlap(DbSession s, DateTimeOffset start, DateTimeOffset? end, long? excludeId)
    {
        var conflict = s.QuerySingle(
            $"""
            SELECT {EntryColumns} FROM time_entry
            WHERE id <> @exclude
              AND start_utc < @end
              AND COALESCE(end_utc, 9223372036854775807) > @start
            ORDER BY start_utc LIMIT 1
            """,
            Mapping.Entry,
            ("@exclude", excludeId ?? -1),
            ("@start", ToUnix(start)),
            ("@end", end is { } e ? ToUnix(e) : long.MaxValue));

        if (conflict is not null)
        {
            var task = TaskService.Get(s, conflict.TaskId);
            var until = conflict.End is { } ce ? ce.ToLocalTime().ToString("HH:mm") : "now";
            throw new UnruhException(
                $"The time overlaps an entry of '{task.Name}' ({conflict.Start.ToLocalTime():yyyy-MM-dd HH:mm}–{until}).");
        }
    }
}
