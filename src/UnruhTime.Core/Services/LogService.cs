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

    /// <summary>Adds an entry for a task, at <paramref name="at"/> (default: now).</summary>
    public LogEntry Add(TaskRef task, string text, DateTimeOffset? at = null)
    {
        var now = clock.Now();
        var when = Truncate(at ?? now);
        text = NormalizeText(text);
        using var s = db.Session();
        var taskId = TaskService.Resolve(s, task, now).Id;
        var id = s.Insert(
            "INSERT INTO log_entry (task_id, at_utc, text) VALUES (@task, @at, @text)",
            ("@task", taskId), ("@at", ToUnix(when)), ("@text", text));
        s.Commit();
        return new LogEntry(id, taskId, when, text);
    }

    /// <summary>Adds an entry for the running task; fails if nothing is running.</summary>
    public LogEntryInfo AddToRunning(string text)
    {
        text = NormalizeText(text);
        var now = clock.Now();
        using var s = db.Session();
        var running = TrackingService.GetRunning(s)
                      ?? throw new UnruhException("Nothing is being tracked. Choose the task for the log entry.");
        var id = s.Insert(
            "INSERT INTO log_entry (task_id, at_utc, text) VALUES (@task, @at, @text)",
            ("@task", running.Task.Id), ("@at", ToUnix(now)), ("@text", text));
        s.Commit();
        return new LogEntryInfo(new LogEntry(id, running.Task.Id, now, text), running.Task, running.Phase);
    }

    /// <summary>Changes text, time and optionally the task of an entry.</summary>
    public LogEntry Update(long id, string text, DateTimeOffset at, TaskRef? task = null)
    {
        text = NormalizeText(text);
        at = Truncate(at);
        using var s = db.Session();
        var entry = GetEntry(s, id);
        var taskId = task is null ? entry.TaskId : TaskService.Resolve(s, task, clock.Now()).Id;
        s.Exec(
            "UPDATE log_entry SET task_id = @task, at_utc = @at, text = @text WHERE id = @id",
            ("@task", taskId), ("@at", ToUnix(at)), ("@text", text), ("@id", id));
        s.Commit();
        return entry with { TaskId = taskId, At = at, Text = text };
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

    /// <summary>The day's entries as Markdown bullets for a daily journal; empty if there are none.</summary>
    public string Markdown(DateOnly day) => JournalMarkdown.Format(OnDay(day));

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
/// Formats log entries for a daily journal (e.g. Obsidian): one bullet per task, in the order the
/// tasks were first logged, with the entries as indented bullets below. A task with a journal link
/// is written as [[link]], otherwise by its name.
/// </summary>
public static class JournalMarkdown
{
    public static string Format(IEnumerable<LogEntryInfo> entries)
    {
        var sb = new StringBuilder();
        foreach (var group in entries.OrderBy(e => e.Entry.At).ThenBy(e => e.Entry.Id).GroupBy(e => e.Task.Id))
        {
            sb.Append("- ").Append(Heading(group.First().Task)).Append('\n');
            foreach (var e in group)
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
