using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>A task offered by the task picker, with its phase and when it was last tracked.</summary>
public sealed record PickerTask(TaskItem Task, Phase Phase, DateTimeOffset? LastUsed);

public sealed class TaskService(UnruhDatabase db, TimeProvider clock)
{
    public IReadOnlyList<TaskItem> List(long phaseId, bool includeArchived = false)
    {
        using var s = db.Session();
        return List(s, phaseId, includeArchived);
    }

    public TaskItem Get(long id)
    {
        using var s = db.Session();
        return Get(s, id);
    }

    /// <summary>
    /// Open tasks of all active phases for the task picker: default phase first, then the most
    /// recently tracked tasks.
    /// </summary>
    public IReadOnlyList<PickerTask> ListForPicker()
    {
        using var s = db.Session();
        var phases = s.Query($"SELECT {PhaseColumns} FROM phase WHERE status = 'active'", Mapping.Phase).ToDictionary(p => p.Id);
        return s.Query(
                $"""
                SELECT {string.Join(", ", TaskColumns.Split(", ").Select(c => "t." + c))},
                       (SELECT MAX(e.start_utc) FROM time_entry e WHERE e.task_id = t.id) AS last_used
                FROM task t JOIN phase p ON p.id = t.phase_id
                WHERE p.status = 'active' AND t.status = 'open'
                ORDER BY p.is_default DESC, last_used IS NULL, last_used DESC, t.sort_order, t.id
                """,
                r => (Task: Mapping.Task(r), LastUsed: r.IsDBNull(8) ? (long?)null : r.GetInt64(8)))
            .Select(x => new PickerTask(
                x.Task,
                phases[x.Task.PhaseId],
                x.LastUsed is { } lu ? DateTimeOffset.FromUnixTimeSeconds(lu) : null))
            .ToList();
    }

    /// <summary>
    /// Finds a task in a phase by name: an exact (case-insensitive) match first, otherwise a unique
    /// partial match.
    /// </summary>
    public TaskItem Resolve(long phaseId, string query)
    {
        using var s = db.Session();
        return Resolve(s, phaseId, query);
    }

    /// <summary>The task of the phase with exactly this name (case-insensitive, archived included), or null.</summary>
    public TaskItem? FindExact(long phaseId, string name)
    {
        using var s = db.Session();
        return FindExact(s, phaseId, name.Trim());
    }

    public TaskItem Add(long phaseId, string name, TimeSpan? planned = null, string? description = null)
    {
        using var s = db.Session();
        var task = Add(s, phaseId, name, planned, description, clock.Now());
        s.Commit();
        return task;
    }

    /// <summary>Saves name, description, planned time, state and sort order of a task.</summary>
    public TaskItem Update(TaskItem task)
    {
        using var s = db.Session();
        var updated = Update(s, task);
        s.Commit();
        return updated;
    }

    public void Delete(long id)
    {
        using var s = db.Session();
        Get(s, id);
        s.Exec("DELETE FROM task WHERE id = @id", ("@id", id));
        s.Commit();
    }

    public TaskItem MoveToPhase(long taskId, long phaseId)
    {
        using var s = db.Session();
        var task = Get(s, taskId);
        var phase = PhaseService.Get(s, phaseId);
        if (task.PhaseId == phaseId)
        {
            return task;
        }

        if (FindExact(s, phaseId, task.Name) is not null)
        {
            throw new UnruhException($"Phase '{phase.Name}' already has a task named '{task.Name}'.");
        }

        s.Exec(
            "UPDATE task SET phase_id = @phase, sort_order = @order WHERE id = @id",
            ("@phase", phaseId), ("@order", NextSortOrder(s, phaseId)), ("@id", taskId));
        s.Commit();
        return Get(taskId);
    }

    /// <summary>Moves all slices of <paramref name="sourceId"/> to <paramref name="targetId"/>, adds the planned times and deletes the source.</summary>
    public TaskItem Merge(long sourceId, long targetId)
    {
        if (sourceId == targetId)
        {
            throw new UnruhException("A task cannot be merged into itself.");
        }

        using var s = db.Session();
        var source = Get(s, sourceId);
        var target = Get(s, targetId);
        var planned = (source.Planned, target.Planned) switch
        {
            (null, null) => (TimeSpan?)null,
            var (a, b) => (a ?? TimeSpan.Zero) + (b ?? TimeSpan.Zero),
        };

        s.Exec("UPDATE time_entry SET task_id = @target WHERE task_id = @source", ("@target", targetId), ("@source", sourceId));
        s.Exec("UPDATE log_entry SET task_id = @target WHERE task_id = @source", ("@target", targetId), ("@source", sourceId));
        s.Exec(
            "INSERT OR IGNORE INTO task_tag (task_id, tag_id) SELECT @target, tag_id FROM task_tag WHERE task_id = @source",
            ("@target", targetId), ("@source", sourceId));
        s.Exec("UPDATE task SET planned_minutes = @planned WHERE id = @id", ("@planned", ToMinutes(planned)), ("@id", targetId));
        s.Exec("DELETE FROM task WHERE id = @id", ("@id", sourceId));
        s.Commit();
        return target with { Planned = planned };
    }

    /// <summary>
    /// Finds or creates the task named in the default phase (reopening it if done or archived), or
    /// returns the existing task; see <see cref="TaskRef"/>.
    /// </summary>
    public TaskItem Ensure(TaskRef task)
    {
        using var s = db.Session();
        var result = Resolve(s, task, clock.Now());
        s.Commit();
        return result;
    }

    internal static TaskItem Resolve(DbSession s, TaskRef task, DateTimeOffset now)
    {
        if (task.Id is { } id)
        {
            return Get(s, id);
        }

        var phase = PhaseService.GetDefault(s);
        if (FindExact(s, phase.Id, task.Name!) is not { } existing)
        {
            return Add(s, phase.Id, task.Name!, task.Planned, null, now);
        }

        ValidatePlanned(task.Planned);
        var planned = task.Planned ?? existing.Planned;
        if (existing.State != TaskState.Open || planned != existing.Planned)
        {
            s.Exec(
                "UPDATE task SET status = 'open', planned_minutes = @planned WHERE id = @id",
                ("@planned", ToMinutes(planned)), ("@id", existing.Id));
        }

        return existing with { State = TaskState.Open, Planned = planned };
    }

    internal static List<TaskItem> List(DbSession s, long phaseId, bool includeArchived)
        => s.Query(
            $"SELECT {TaskColumns} FROM task WHERE phase_id = @phase {(includeArchived ? "" : "AND status <> 'archived'")} ORDER BY sort_order, id",
            Mapping.Task,
            ("@phase", phaseId));

    internal static TaskItem Get(DbSession s, long id)
        => s.QuerySingle($"SELECT {TaskColumns} FROM task WHERE id = @id", Mapping.Task, ("@id", id))
           ?? throw new UnruhException($"Task {id} does not exist.");

    internal static TaskItem? FindExact(DbSession s, long phaseId, string name)
        => s.QuerySingle(
            $"SELECT {TaskColumns} FROM task WHERE phase_id = @phase AND name = @name",
            Mapping.Task,
            ("@phase", phaseId), ("@name", name.Trim()));

    internal static TaskItem Resolve(DbSession s, long phaseId, string query)
    {
        if (FindExact(s, phaseId, query) is { } exact)
        {
            return exact;
        }

        var q = query.Trim();
        var matches = List(s, phaseId, includeArchived: true)
            .Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var phase = PhaseService.Get(s, phaseId);
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new UnruhException($"No task matching '{q}' in phase '{phase.Name}'."),
            _ => throw new UnruhException(
                $"'{q}' matches several tasks in phase '{phase.Name}': {string.Join(", ", matches.Select(t => $"'{t.Name}'"))}."),
        };
    }

    internal static TaskItem Add(DbSession s, long phaseId, string name, TimeSpan? planned, string? description, DateTimeOffset now)
    {
        name = ValidateName(name, "Task");
        var phase = PhaseService.Get(s, phaseId);
        if (FindExact(s, phaseId, name) is { } existing)
        {
            throw new UnruhException($"Phase '{phase.Name}' already has a task named '{existing.Name}'.");
        }

        ValidatePlanned(planned);
        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        var order = NextSortOrder(s, phaseId);
        var id = s.Insert(
            """
            INSERT INTO task (phase_id, name, description, planned_minutes, status, sort_order, created_utc)
            VALUES (@phase, @name, @description, @planned, 'open', @order, @now)
            """,
            ("@phase", phaseId), ("@name", name), ("@description", description),
            ("@planned", ToMinutes(planned)), ("@order", order), ("@now", ToUnix(now)));
        return new TaskItem(id, phaseId, name, description, planned, TaskState.Open, order);
    }

    internal static TaskItem Update(DbSession s, TaskItem task)
    {
        var current = Get(s, task.Id);
        var name = ValidateName(task.Name, "Task");
        if (FindExact(s, current.PhaseId, name) is { } other && other.Id != task.Id)
        {
            throw new UnruhException($"This phase already has a task named '{other.Name}'.");
        }

        ValidatePlanned(task.Planned);
        var description = string.IsNullOrWhiteSpace(task.Description) ? null : task.Description.Trim();
        var link = NormalizeJournalLink(task.JournalLink);
        s.Exec(
            """
            UPDATE task SET name = @name, description = @description, planned_minutes = @planned,
                            status = @status, sort_order = @order, journal_link = @link
            WHERE id = @id
            """,
            ("@name", name), ("@description", description), ("@planned", ToMinutes(task.Planned)),
            ("@status", task.State.ToDb()), ("@order", task.SortOrder), ("@link", link), ("@id", task.Id));
        return task with { PhaseId = current.PhaseId, Name = name, Description = description, JournalLink = link };
    }

    /// <summary>
    /// The journal link of a task: a note name such as "Project Alpha" (written as [[Project Alpha]]).
    /// Surrounding [[ ]] typed by the user are removed; empty means none.
    /// </summary>
    public static string? NormalizeJournalLink(string? link)
    {
        var t = link?.Trim() ?? string.Empty;
        if (t.StartsWith("[[", StringComparison.Ordinal) && t.EndsWith("]]", StringComparison.Ordinal) && t.Length >= 4)
        {
            t = t[2..^2].Trim();
        }

        if (t.Length == 0)
        {
            return null;
        }

        if (t.Any(char.IsControl) || t.Contains("[[", StringComparison.Ordinal) || t.Contains("]]", StringComparison.Ordinal))
        {
            throw new UnruhException("The journal link must be a single line without [[ or ]] inside, e.g. Project Alpha or Projects/Alpha|Alpha.");
        }

        return t;
    }

    private static void ValidatePlanned(TimeSpan? planned)
    {
        if (planned < TimeSpan.Zero)
        {
            throw new UnruhException("Planned time must not be negative.");
        }
    }

    private static int NextSortOrder(DbSession s, long phaseId)
        => Convert.ToInt32(s.Scalar("SELECT COALESCE(MAX(sort_order), 0) + 1 FROM task WHERE phase_id = @phase", ("@phase", phaseId)) ?? 1);
}
