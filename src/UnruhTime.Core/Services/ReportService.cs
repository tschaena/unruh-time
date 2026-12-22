using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

public sealed record ReportRow(TaskItem Task, TimeSpan Actual)
{
    public TimeSpan? Planned => Task.Planned;

    /// <summary>Actual minus planned; null for unplanned tasks.</summary>
    public TimeSpan? Difference => Planned is { } p ? Actual - p : null;

    /// <summary>Actual as a percentage of planned; null if nothing (or zero) was planned.</summary>
    public double? Percent => Planned is { } p && p > TimeSpan.Zero ? Actual / p * 100 : null;
}

public sealed record PhaseReport(Phase Phase, IReadOnlyList<ReportRow> Rows, DateTimeOffset GeneratedAt)
{
    public TimeSpan TotalPlanned => Rows.Aggregate(TimeSpan.Zero, (sum, r) => sum + (r.Planned ?? TimeSpan.Zero));

    public TimeSpan TotalActual => Rows.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.Actual);

    public TimeSpan TotalDifference => TotalActual - TotalPlanned;

    public double? TotalPercent => TotalPlanned > TimeSpan.Zero ? TotalActual / TotalPlanned * 100 : null;
}

/// <summary>One task worked on during a day: the time inside that day and the all-time actual.</summary>
public sealed record DayReportRow(TaskItem Task, Phase Phase, TimeSpan OnDay, TimeSpan Total);

/// <summary>The tasks of one local day; <see cref="Start"/> and <see cref="End"/> bound the tracked time inside it.</summary>
public sealed record DayReport(DateOnly Day, IReadOnlyList<DayReportRow> Rows, DateTimeOffset? Start, DateTimeOffset? End)
{
    public TimeSpan TotalOnDay => Rows.Aggregate(TimeSpan.Zero, (sum, r) => sum + r.OnDay);
}

public sealed class ReportService(UnruhDatabase db, TimeProvider clock)
{
    /// <summary>Planned vs. actual per task of the phase, archived tasks included. A running slice counts up to now.</summary>
    public PhaseReport ForPhase(long phaseId)
    {
        var now = clock.Now();
        using var s = db.Session();
        var phase = PhaseService.Get(s, phaseId);
        var actuals = Actuals(s, phaseId, now);
        var rows = TaskService.List(s, phaseId, includeArchived: true)
            .Select(t => new ReportRow(t, actuals.GetValueOrDefault(t.Id)))
            .ToList();
        return new PhaseReport(phase, rows, now);
    }

    /// <summary>
    /// Time per task on a local day, most first. Slices crossing midnight count only with the part inside
    /// the day; a running slice counts up to now.
    /// </summary>
    public DayReport ForDay(DateOnly day)
    {
        var now = clock.Now();
        var (from, to) = SliceService.DayRange(day, clock.LocalTimeZone);
        using var s = db.Session();
        var worked = s.Query(
            """
            SELECT task_id,
                   SUM(MIN(COALESCE(end_utc, @now), @to) - MAX(start_utc, @from)),
                   MIN(MAX(start_utc, @from)),
                   MAX(MIN(COALESCE(end_utc, @now), @to))
            FROM time_entry
            WHERE start_utc < @to AND COALESCE(end_utc, @now) > @from
            GROUP BY task_id
            """,
            r => (TaskId: r.GetInt64(0), Seconds: r.GetInt64(1), Start: r.GetInt64(2), End: r.GetInt64(3)),
            ("@from", ToUnix(from)), ("@to", ToUnix(to)), ("@now", ToUnix(now))).ToList();

        var rows = worked
            .Select(w =>
            {
                var task = TaskService.Get(s, w.TaskId);
                var total = Actuals(s, task.PhaseId, now).GetValueOrDefault(task.Id);
                return new DayReportRow(task, PhaseService.Get(s, task.PhaseId), TimeSpan.FromSeconds(w.Seconds), total);
            })
            .OrderByDescending(r => r.OnDay)
            .ThenBy(r => r.Task.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new DayReport(
            day,
            rows,
            worked.Count == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(worked.Min(w => w.Start)),
            worked.Count == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(worked.Max(w => w.End)));
    }

    /// <summary>Actual time per task id of a phase.</summary>
    public IReadOnlyDictionary<long, TimeSpan> ActualsOfPhase(long phaseId)
    {
        using var s = db.Session();
        return Actuals(s, phaseId, clock.Now());
    }

    internal static Dictionary<long, TimeSpan> Actuals(DbSession s, long phaseId, DateTimeOffset now)
        => s.Query(
                """
                SELECT e.task_id, SUM(COALESCE(e.end_utc, @now) - e.start_utc)
                FROM time_entry e JOIN task t ON t.id = e.task_id
                WHERE t.phase_id = @phase
                GROUP BY e.task_id
                """,
                r => (TaskId: r.GetInt64(0), Seconds: r.GetInt64(1)),
                ("@phase", phaseId), ("@now", ToUnix(now)))
            .ToDictionary(x => x.TaskId, x => TimeSpan.FromSeconds(Math.Max(0, x.Seconds)));
}
