using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

public sealed record Tag(long Id, string Name, bool Archived);

/// <summary>A tag with how many tasks carry it and the time tracked on them (a running slice counts up to now).</summary>
public sealed record TagSummary(Tag Tag, int TaskCount, TimeSpan Tracked);

/// <summary>Time per tag and local calendar week (Monday to Sunday).</summary>
/// <param name="Weeks">First day (Monday) of each week, oldest first; weeks without activity are included.</param>
/// <param name="Series">One entry per requested tag, with the time of each week.</param>
/// <param name="Total">All tracked time per week, tagged or not.</param>
/// <param name="Untagged">Time per week on tasks without any tag.</param>
/// <remarks>
/// A task with several tags counts fully for each of them, so the series add up to more than
/// <paramref name="Total"/>. Use <paramref name="Total"/> for the overall figure.
/// </remarks>
public sealed record TagWeekly(
    IReadOnlyList<DateOnly> Weeks,
    IReadOnlyList<TagSeries> Series,
    IReadOnlyList<TimeSpan> Total,
    IReadOnlyList<TimeSpan> Untagged);

public sealed record TagSeries(Tag Tag, IReadOnlyList<TimeSpan> PerWeek)
{
    public TimeSpan Sum => PerWeek.Aggregate(TimeSpan.Zero, (a, b) => a + b);
}

/// <summary>A task carrying one of the asked tags, with its phase and time (see <see cref="TagService.TasksOf"/>).</summary>
public sealed record TagTaskRow(Phase Phase, TaskItem Task, IReadOnlyList<Tag> Tags, TimeSpan InPeriod, TimeSpan Total);

public sealed class TagService(UnruhDatabase db, TimeProvider clock)
{
    private const string TagColumns = "id, name, archived";

    public IReadOnlyList<Tag> List(bool includeArchived = true)
    {
        using var s = db.Session();
        return s.Query(
            $"SELECT {TagColumns} FROM tag {(includeArchived ? "" : "WHERE archived = 0")} ORDER BY name",
            ToTag);
    }

    public Tag Get(long id)
    {
        using var s = db.Session();
        return Get(s, id);
    }

    /// <summary>The tag with this name (case-insensitive; a leading # is ignored), or null.</summary>
    public Tag? Find(string name)
    {
        using var s = db.Session();
        return Find(s, NormalizeName(name));
    }

    /// <summary>Every tag with its task count and tracked time, archived ones included.</summary>
    public IReadOnlyList<TagSummary> Summaries()
    {
        var now = clock.Now();
        using var s = db.Session();
        return s.Query(
            """
            SELECT g.id, g.name, g.archived,
                   (SELECT COUNT(*) FROM task_tag tt WHERE tt.tag_id = g.id),
                   COALESCE((SELECT SUM(COALESCE(e.end_utc, @now) - e.start_utc)
                             FROM time_entry e JOIN task_tag tt ON tt.task_id = e.task_id
                             WHERE tt.tag_id = g.id), 0)
            FROM tag g ORDER BY g.name
            """,
            r => new TagSummary(ToTag(r), r.GetInt32(3), TimeSpan.FromSeconds(Math.Max(0, r.GetInt64(4)))),
            ("@now", ToUnix(now)));
    }

    public Tag Create(string name)
    {
        using var s = db.Session();
        var tag = Ensure(s, NormalizeName(name));
        s.Commit();
        return tag;
    }

    /// <summary>Renames a tag for all its tasks. Fails if the new name is taken; use <see cref="Merge"/> then.</summary>
    public Tag Rename(long id, string name)
    {
        using var s = db.Session();
        var tag = Get(s, id);
        var newName = NormalizeName(name);
        if (Find(s, newName) is { } other && other.Id != id)
        {
            throw new UnruhException($"A tag named '{other.Name}' already exists. Merge the tags instead.");
        }

        s.Exec("UPDATE tag SET name = @name WHERE id = @id", ("@name", newName), ("@id", id));
        s.Commit();
        return tag with { Name = newName };
    }

    /// <summary>Moves all tasks of <paramref name="sourceId"/> to <paramref name="targetId"/> and deletes the source.</summary>
    public Tag Merge(long sourceId, long targetId)
    {
        if (sourceId == targetId)
        {
            throw new UnruhException("A tag cannot be merged into itself.");
        }

        using var s = db.Session();
        Get(s, sourceId);
        var target = Get(s, targetId);
        s.Exec(
            "INSERT OR IGNORE INTO task_tag (task_id, tag_id) SELECT task_id, @target FROM task_tag WHERE tag_id = @source",
            ("@target", targetId), ("@source", sourceId));
        s.Exec("DELETE FROM tag WHERE id = @id", ("@id", sourceId));
        s.Commit();
        return target;
    }

    /// <summary>An archived tag is no longer offered when tagging, but stays on its tasks and in the statistics.</summary>
    public Tag SetArchived(long id, bool archived)
    {
        using var s = db.Session();
        var tag = Get(s, id);
        s.Exec("UPDATE tag SET archived = @a WHERE id = @id", ("@a", archived ? 1 : 0), ("@id", id));
        s.Commit();
        return tag with { Archived = archived };
    }

    /// <summary>Deletes the tag and takes it off its tasks; the tasks and their time stay.</summary>
    public void Delete(long id)
    {
        using var s = db.Session();
        Get(s, id);
        s.Exec("DELETE FROM tag WHERE id = @id", ("@id", id));
        s.Commit();
    }

    public IReadOnlyList<Tag> TagsOf(long taskId)
    {
        using var s = db.Session();
        return TagsOf(s, taskId);
    }

    /// <summary>The tags of every task that has any, by task id.</summary>
    public IReadOnlyDictionary<long, IReadOnlyList<Tag>> TagsByTask()
    {
        using var s = db.Session();
        return s.Query(
                """
                SELECT tt.task_id, g.id, g.name, g.archived
                FROM task_tag tt JOIN tag g ON g.id = tt.tag_id
                ORDER BY g.name
                """,
                r => (TaskId: r.GetInt64(0), Tag: new Tag(r.GetInt64(1), r.GetString(2), r.GetInt64(3) == 1)))
            .GroupBy(x => x.TaskId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Tag>)g.Select(x => x.Tag).ToList());
    }

    /// <summary>
    /// Sets exactly these tags on the task; tags that do not exist yet are created. Names that differ
    /// only in case are the same tag.
    /// </summary>
    public IReadOnlyList<Tag> SetTags(long taskId, IEnumerable<string> names)
    {
        using var s = db.Session();
        TaskService.Get(s, taskId);
        var wanted = names.Select(NormalizeName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => Ensure(s, n))
            .ToList();
        s.Exec("DELETE FROM task_tag WHERE task_id = @task", ("@task", taskId));
        foreach (var tag in wanted)
        {
            s.Exec("INSERT INTO task_tag (task_id, tag_id) VALUES (@task, @tag)", ("@task", taskId), ("@tag", tag.Id));
        }

        s.Commit();
        return wanted.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The first day of the week <paramref name="weeks"/> - 1 weeks ago, and the last day of this week.</summary>
    private (DateOnly From, DateOnly To) LastWeeks(int weeks)
    {
        if (weeks < 1)
        {
            throw new UnruhException("Show at least one week.");
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.Now(), clock.LocalTimeZone).Date);
        var thisWeek = WeekStart(today);
        return (thisWeek.AddDays(-7 * (weeks - 1)), thisWeek.AddDays(6));
    }

    /// <summary>
    /// Time per week for the given tags over the last <paramref name="weeks"/> local calendar weeks,
    /// the current one included. A running slice counts up to now; a slice crossing a week boundary
    /// is split there.
    /// </summary>
    public TagWeekly Weekly(IReadOnlyCollection<long> tagIds, int weeks)
    {
        var (from, to) = LastWeeks(weeks);
        return Weekly(tagIds, from, to);
    }

    /// <summary>
    /// Time per week for the given tags between two local days (both included). The weeks are the calendar weeks
    /// the range touches; time outside the range is not counted, so the first and last week may be partial.
    /// </summary>
    public TagWeekly Weekly(IReadOnlyCollection<long> tagIds, DateOnly fromDay, DateOnly toDay)
    {
        if (toDay < fromDay)
        {
            throw new UnruhException("The end of the range is before its start.");
        }

        var zone = clock.LocalTimeZone;
        var now = clock.Now();
        var weekStarts = new List<DateOnly>();
        for (var w = WeekStart(fromDay); w <= toDay; w = w.AddDays(7))
        {
            weekStarts.Add(w);
        }

        if (weekStarts.Count > 520)
        {
            throw new UnruhException("The range is too long (at most 10 years).");
        }

        var weeks = weekStarts.Count;
        var from = LocalMidnightUtc(fromDay, zone);
        var to = LocalMidnightUtc(toDay.AddDays(1), zone);

        using var s = db.Session();
        var tags = tagIds.Select(id => Get(s, id)).ToList();
        var tagsOfTask = s.Query(
                "SELECT task_id, tag_id FROM task_tag",
                r => (Task: r.GetInt64(0), Tag: r.GetInt64(1)))
            .ToLookup(x => x.Task, x => x.Tag);
        var slices = s.Query(
            "SELECT task_id, start_utc, end_utc FROM time_entry WHERE (end_utc IS NULL OR end_utc > @from) AND start_utc < @to",
            r => (Task: r.GetInt64(0), Start: DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1)),
                  End: r.GetInt64OrNull(2) is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : now),
            ("@from", ToUnix(from)), ("@to", ToUnix(to)));

        var total = new TimeSpan[weeks];
        var untagged = new TimeSpan[weeks];
        var perTag = tags.ToDictionary(t => t.Id, _ => new TimeSpan[weeks]);
        foreach (var (task, start, end) in slices)
        {
            var taskTags = tagsOfTask[task].ToList();
            var clippedEnd = end > to ? to : end;
            foreach (var (weekStart, length) in SplitByWeek(start < from ? from : start, clippedEnd, zone))
            {
                var index = weekStarts.IndexOf(weekStart);
                if (index < 0)
                {
                    continue;
                }

                total[index] += length;
                if (taskTags.Count == 0)
                {
                    untagged[index] += length;
                }

                foreach (var tagId in taskTags.Where(perTag.ContainsKey))
                {
                    perTag[tagId][index] += length;
                }
            }
        }

        return new TagWeekly(
            weekStarts,
            tags.Select(t => new TagSeries(t, perTag[t.Id])).ToList(),
            total,
            untagged);
    }

    /// <summary>
    /// The tasks that carry at least one of the tags, with their phase, all their tags and the time
    /// tracked on them: within the last <paramref name="weeks"/> weeks (same window as <see cref="Weekly"/>)
    /// and in total. A running slice counts up to now.
    /// </summary>
    public IReadOnlyList<TagTaskRow> TasksOf(IReadOnlyCollection<long> tagIds, int weeks)
    {
        var (from, to) = LastWeeks(weeks);
        return TasksOf(tagIds, from, to);
    }

    /// <summary><see cref="TasksOf(IReadOnlyCollection{long}, int)"/> for the time between two local days (both included).</summary>
    public IReadOnlyList<TagTaskRow> TasksOf(IReadOnlyCollection<long> tagIds, DateOnly fromDay, DateOnly toDay)
    {
        if (tagIds.Count == 0)
        {
            return [];
        }

        var zone = clock.LocalTimeZone;
        var now = clock.Now();
        var from = LocalMidnightUtc(fromDay, zone);
        var to = LocalMidnightUtc(toDay.AddDays(1), zone);

        using var s = db.Session();
        var idList = string.Join(',', tagIds); // numbers only
        var taskIds = s.Query($"SELECT DISTINCT task_id FROM task_tag WHERE tag_id IN ({idList})", r => r.GetInt64(0));
        if (taskIds.Count == 0)
        {
            return [];
        }

        var slices = s.Query(
                $"SELECT task_id, start_utc, end_utc FROM time_entry WHERE task_id IN ({string.Join(',', taskIds)})",
                r => (Task: r.GetInt64(0), Start: DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1)),
                      End: r.GetInt64OrNull(2) is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : now))
            .ToLookup(x => x.Task);
        var phases = new Dictionary<long, Phase>();
        var rows = new List<TagTaskRow>();
        foreach (var id in taskIds)
        {
            var task = TaskService.Get(s, id);
            if (!phases.TryGetValue(task.PhaseId, out var phase))
            {
                phases[task.PhaseId] = phase = PhaseService.Get(s, task.PhaseId);
            }

            var total = TimeSpan.Zero;
            var inPeriod = TimeSpan.Zero;
            foreach (var (_, start, end) in slices[id])
            {
                total += end > start ? end - start : TimeSpan.Zero;
                var clipped = start < from ? from : start;
                var clippedEnd = end > to ? to : end;
                inPeriod += clippedEnd > clipped ? clippedEnd - clipped : TimeSpan.Zero;
            }

            rows.Add(new TagTaskRow(phase, task, TagsOf(s, id), inPeriod, total));
        }

        return rows;
    }

    /// <summary>
    /// The tag name for user input: a leading # is dropped; it must be a single word without
    /// whitespace or control characters.
    /// </summary>
    public static string NormalizeName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim().TrimStart('#');
        if (trimmed.Length == 0)
        {
            throw new UnruhException("Tag name must not be empty.");
        }

        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == ','))
        {
            throw new UnruhException("A tag must be a single word without spaces or commas, e.g. client-x.");
        }

        return trimmed;
    }

    internal static IReadOnlyList<Tag> TagsOf(DbSession s, long taskId)
        => s.Query(
            $"SELECT g.id, g.name, g.archived FROM tag g JOIN task_tag tt ON tt.tag_id = g.id WHERE tt.task_id = @task ORDER BY g.name",
            ToTag,
            ("@task", taskId));

    /// <summary>Adds the (normalized) tags to the task, creating missing ones; tags it already has stay.</summary>
    internal static void AddTags(DbSession s, long taskId, IEnumerable<string> normalizedNames)
    {
        foreach (var name in normalizedNames)
        {
            s.Exec(
                "INSERT OR IGNORE INTO task_tag (task_id, tag_id) VALUES (@task, @tag)",
                ("@task", taskId), ("@tag", Ensure(s, name).Id));
        }
    }

    internal static Tag Ensure(DbSession s, string normalizedName)
    {
        if (Find(s, normalizedName) is { } existing)
        {
            return existing;
        }

        var id = s.Insert("INSERT INTO tag (name) VALUES (@name)", ("@name", normalizedName));
        return new Tag(id, normalizedName, false);
    }

    private static Tag Get(DbSession s, long id)
        => s.QuerySingle($"SELECT {TagColumns} FROM tag WHERE id = @id", ToTag, ("@id", id))
           ?? throw new UnruhException($"Tag {id} does not exist.");

    private static Tag? Find(DbSession s, string normalizedName)
        => s.QuerySingle($"SELECT {TagColumns} FROM tag WHERE name = @name", ToTag, ("@name", normalizedName));

    private static Tag ToTag(Microsoft.Data.Sqlite.SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetInt64(2) == 1);

    private static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static DateTimeOffset LocalMidnightUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    private static IEnumerable<(DateOnly Week, TimeSpan Length)> SplitByWeek(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        var cursor = start;
        while (cursor < end)
        {
            var week = WeekStart(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, zone).Date));
            var next = LocalMidnightUtc(week.AddDays(7), zone);
            var segmentEnd = next < end ? next : end;
            yield return (week, segmentEnd - cursor);
            cursor = segmentEnd;
        }
    }
}
