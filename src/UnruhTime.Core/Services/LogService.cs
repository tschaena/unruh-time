using System.Text;
using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>A log entry together with its task and phase.</summary>
public sealed record LogEntryInfo(LogEntry Entry, TaskItem Task, Phase Phase);

/// <summary>
/// The log book: short lines of what was done, written for a task during the day (usually the running
/// one), and exported per day as Markdown bullets grouped by task, for a daily journal.
/// </summary>
public sealed class LogService(UnruhDatabase db, TimeProvider clock)
{
    private static string LogColumnsOf(string alias) => string.Join(", ", LogColumns.Split(", ").Select(c => alias + "." + c));

    public LogEntryInfo Get(long id)
    {
        using var s = db.Session();
        return Info(s, GetEntry(s, id));
    }

    /// <summary>
    /// Adds an entry for a task. With <paramref name="sliceId"/> it belongs to that slice of the task;
    /// otherwise to the task's slice at <paramref name="at"/> (default: now), if there is one, unless
    /// <paramref name="inferSlice"/> is false (then it belongs to no slice).
    /// </summary>
    public LogEntry Add(TaskRef task, string text, DateTimeOffset? at = null, long? sliceId = null, bool inferSlice = true)
    {
        var now = clock.Now();
        text = NormalizeText(text);
        using var s = db.Session();
        var taskId = TaskService.Resolve(s, task, now).Id;
        DateTimeOffset when;
        if (sliceId is { } sid)
        {
            var slice = SliceOfTask(s, sid, taskId);
            when = Inside(slice, at ?? now, now);
        }
        else
        {
            when = Truncate(at ?? now);
            sliceId = inferSlice ? SliceAt(s, taskId, when)?.Id : null;
        }

        var id = Insert(s, taskId, when, text, sliceId);
        s.Commit();
        return new LogEntry(id, taskId, when, text, sliceId);
    }

    /// <summary>
    /// Adds an entry for the running task in its current slice or, if nothing runs, for the last tracked
    /// task (no slice). Fails if nothing was ever tracked.
    /// </summary>
    public LogEntryInfo AddQuick(string text)
    {
        text = NormalizeText(text);
        var now = clock.Now();
        using var s = db.Session();
        var running = TrackingService.GetRunning(s);
        var task = running?.Task ?? TrackingService.GetLast(s)?.Task
                   ?? throw new UnruhException("Nothing has been tracked yet. Choose the task for the log entry.");
        var sliceId = running?.Slice.Id;
        var phase = PhaseService.Get(s, task.PhaseId);
        var id = Insert(s, task.Id, now, text, sliceId);
        s.Commit();
        return new LogEntryInfo(new LogEntry(id, task.Id, now, text, sliceId), task, phase);
    }

    /// <summary>Adds an entry for the running task; fails if nothing is running.</summary>
    public LogEntryInfo AddToRunning(string text)
    {
        text = NormalizeText(text);
        var now = clock.Now();
        using var s = db.Session();
        var running = TrackingService.GetRunning(s)
                      ?? throw new UnruhException("Nothing is being tracked. Choose the task for the log entry.");
        var id = Insert(s, running.Task.Id, now, text, running.Slice.Id);
        s.Commit();
        return new LogEntryInfo(new LogEntry(id, running.Task.Id, now, text, running.Slice.Id), running.Task, running.Phase);
    }

    /// <summary>Changes text, time and optionally the task of an entry; the slice follows the time.</summary>
    public LogEntry Update(long id, string text, DateTimeOffset at, TaskRef? task = null)
    {
        text = NormalizeText(text);
        at = Truncate(at);
        using var s = db.Session();
        var entry = GetEntry(s, id);
        var taskId = task is null ? entry.TaskId : TaskService.Resolve(s, task, clock.Now()).Id;
        var sliceId = SliceAt(s, taskId, at)?.Id;
        Save(s, id, taskId, at, text, sliceId);
        s.Commit();
        return entry with { TaskId = taskId, At = at, Text = text, SliceId = sliceId };
    }

    /// <summary>
    /// Changes text and task of an entry and puts it into a slice of that task (<paramref name="sliceId"/>)
    /// or into no slice on <paramref name="day"/>. Its time stays where it fits, so the order is kept.
    /// </summary>
    public LogEntry Update(long id, string text, TaskRef? task, long? sliceId, DateOnly day)
    {
        text = NormalizeText(text);
        var now = clock.Now();
        using var s = db.Session();
        var entry = GetEntry(s, id);
        var taskId = task is null ? entry.TaskId : TaskService.Resolve(s, task, now).Id;
        DateTimeOffset at;
        if (sliceId is { } sid)
        {
            at = Inside(SliceOfTask(s, sid, taskId), entry.At, now);
        }
        else
        {
            var (from, to) = DayRange(day);
            at = entry.At >= from && entry.At < to ? entry.At : from.AddHours(12);
        }

        Save(s, id, taskId, at, text, sliceId);
        s.Commit();
        return entry with { TaskId = taskId, At = at, Text = text, SliceId = sliceId };
    }

    public void Delete(IEnumerable<long> ids)
    {
        using var s = db.Session();
        foreach (var id in ids.Distinct())
        {
            GetEntry(s, id);
            s.Exec("DELETE FROM log_entry WHERE id = @id", ("@id", id));
        }

        s.Commit();
    }

    /// <summary>The entries of a local day (in the clock's time zone), oldest first.</summary>
    public IReadOnlyList<LogEntryInfo> OnDay(DateOnly day)
    {
        var (from, to) = DayRange(day);
        using var s = db.Session();
        var tasks = new Dictionary<long, TaskItem>();
        var phases = new Dictionary<long, Phase>();
        return s.Query(
                $"SELECT {LogColumnsOf("l")} FROM log_entry l WHERE l.at_utc >= @from AND l.at_utc < @to ORDER BY l.at_utc, l.id",
                Mapping.Log,
                ("@from", ToUnix(from)), ("@to", ToUnix(to)))
            .Select(e =>
            {
                if (!tasks.TryGetValue(e.TaskId, out var task))
                {
                    tasks[e.TaskId] = task = TaskService.Get(s, e.TaskId);
                }

                if (!phases.TryGetValue(task.PhaseId, out var phase))
                {
                    phases[task.PhaseId] = phase = PhaseService.Get(s, task.PhaseId);
                }

                return new LogEntryInfo(e, task, phase);
            })
            .ToList();
    }

    /// <summary>All entries of a task, oldest first.</summary>
    public IReadOnlyList<LogEntryInfo> OfTask(long taskId)
    {
        using var s = db.Session();
        var task = TaskService.Get(s, taskId);
        var phase = PhaseService.Get(s, task.PhaseId);
        return s.Query($"SELECT {LogColumns} FROM log_entry WHERE task_id = @task ORDER BY at_utc, id", Mapping.Log, ("@task", taskId))
            .Select(e => new LogEntryInfo(e, task, phase))
            .ToList();
    }

    /// <summary>
    /// The day as Markdown bullets for a daily journal: every task worked on (tracked time) or logged
    /// that day, with its entries as sub-bullets; empty if there is neither.
    /// </summary>
    public string Markdown(DateOnly day) => JournalMarkdown.Format(OnDay(day), WorkedOn(day));

    /// <summary>The tasks with tracked time on a local day, each with the start of its first slice (clipped to the day).</summary>
    public IReadOnlyList<(TaskItem Task, DateTimeOffset First)> WorkedOn(DateOnly day)
    {
        var (from, to) = DayRange(day);
        var now = clock.Now();
        using var s = db.Session();
        return s.Query(
                """
                SELECT task_id, MIN(MAX(start_utc, @from)) FROM time_entry
                WHERE start_utc < @to AND COALESCE(end_utc, @now) > @from
                GROUP BY task_id
                """,
                r => (TaskId: r.GetInt64(0), First: DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1))),
                ("@from", ToUnix(from)), ("@to", ToUnix(to)), ("@now", ToUnix(now)))
            .Select(w => (TaskService.Get(s, w.TaskId), w.First))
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

    /// <summary>One line: line breaks become spaces, surrounding white space is removed.</summary>
    public static string NormalizeText(string? text)
    {
        var t = string.Join(' ', (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()))
            .Trim();
        if (t.Length == 0)
        {
            throw new UnruhException("Please enter what you did.");
        }

        return new string(t.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
    }

    private static long Insert(DbSession s, long taskId, DateTimeOffset at, string text, long? sliceId)
        => s.Insert(
            "INSERT INTO log_entry (task_id, at_utc, text, slice_id) VALUES (@task, @at, @text, @slice)",
            ("@task", taskId), ("@at", ToUnix(at)), ("@text", text), ("@slice", sliceId));

    private static void Save(DbSession s, long id, long taskId, DateTimeOffset at, string text, long? sliceId)
        => s.Exec(
            "UPDATE log_entry SET task_id = @task, at_utc = @at, text = @text, slice_id = @slice WHERE id = @id",
            ("@task", taskId), ("@at", ToUnix(at)), ("@text", text), ("@slice", sliceId), ("@id", id));

    /// <summary>The slice of the task that contains <paramref name="at"/>, if any.</summary>
    private static TimeSlice? SliceAt(DbSession s, long taskId, DateTimeOffset at)
        => s.QuerySingle(
            $"""
            SELECT {SliceColumns} FROM time_entry
            WHERE task_id = @task AND start_utc <= @at AND (end_utc IS NULL OR end_utc > @at)
            ORDER BY start_utc DESC LIMIT 1
            """,
            Mapping.Slice, ("@task", taskId), ("@at", ToUnix(at)));

    private static TimeSlice SliceOfTask(DbSession s, long sliceId, long taskId)
    {
        var slice = s.QuerySingle($"SELECT {SliceColumns} FROM time_entry WHERE id = @id", Mapping.Slice, ("@id", sliceId))
                    ?? throw new UnruhException("This time slice no longer exists.");
        return slice.TaskId == taskId
            ? slice
            : throw new UnruhException("The time slice belongs to another task.");
    }

    /// <summary><paramref name="at"/> if it lies inside the slice, else the slice's start (keeps the day and an order).</summary>
    private static DateTimeOffset Inside(TimeSlice slice, DateTimeOffset at, DateTimeOffset now)
    {
        at = Truncate(at);
        return at >= slice.Start && at < (slice.End ?? now.AddSeconds(1)) ? at : slice.Start;
    }

    private static LogEntry GetEntry(DbSession s, long id)
        => s.QuerySingle($"SELECT {LogColumns} FROM log_entry WHERE id = @id", Mapping.Log, ("@id", id))
           ?? throw new UnruhException("This log entry no longer exists.");

    private static LogEntryInfo Info(DbSession s, LogEntry entry)
    {
        var task = TaskService.Get(s, entry.TaskId);
        return new LogEntryInfo(entry, task, PhaseService.Get(s, task.PhaseId));
    }
}

/// <summary>
/// Formats a day for a daily journal (e.g. Obsidian): one bullet per task worked on or logged, in the
/// order the tasks were first worked on or logged, with the log entries as indented bullets below (a
/// task worked on without entries has none). A task with a journal link is written as [[link]],
/// otherwise by its name.
/// </summary>
public static class JournalMarkdown
{
    public static string Format(IEnumerable<LogEntryInfo> entries, IEnumerable<(TaskItem Task, DateTimeOffset First)>? workedOn = null)
    {
        var byTask = entries.OrderBy(e => e.Entry.At).ThenBy(e => e.Entry.Id).GroupBy(e => e.Task.Id).ToList();
        var tasks = new Dictionary<long, (TaskItem Task, DateTimeOffset First)>();
        foreach (var w in workedOn ?? [])
        {
            tasks[w.Task.Id] = w;
        }

        foreach (var g in byTask)
        {
            var firstEntry = g.First();
            tasks[g.Key] = tasks.TryGetValue(g.Key, out var w) && w.First <= firstEntry.Entry.At
                ? w with { Task = firstEntry.Task }
                : (firstEntry.Task, firstEntry.Entry.At);
        }

        var entriesOf = byTask.ToDictionary(g => g.Key, g => g.ToList());
        var sb = new StringBuilder();
        foreach (var (task, _) in tasks.Values.OrderBy(t => t.First).ThenBy(t => t.Task.Id))
        {
            sb.Append("- ").Append(Heading(task)).Append('\n');
            foreach (var e in entriesOf.GetValueOrDefault(task.Id, []))
            {
                sb.Append("\t- ").Append(e.Entry.Text).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>How a task appears as the parent bullet: [[link]] or its name.</summary>
    public static string Heading(TaskItem task)
        => task.JournalLink is { Length: > 0 } link ? $"[[{link}]]" : task.Name;
}
