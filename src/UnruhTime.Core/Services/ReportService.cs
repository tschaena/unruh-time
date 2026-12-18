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
