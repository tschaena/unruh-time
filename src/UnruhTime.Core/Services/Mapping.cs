using Microsoft.Data.Sqlite;
using UnruhTime.Core.Data;

namespace UnruhTime.Core.Services;

internal static class Mapping
{
    public const string PhaseColumns = "id, name, is_default, status";
    public const string TaskColumns = "id, phase_id, name, description, planned_minutes, status, sort_order, journal_link";
    public const string LogColumns = "id, task_id, at_utc, text, slice_id";
    public const string SliceColumns = "id, task_id, start_utc, end_utc, note";

    public static Phase Phase(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetInt64(2) == 1,
        EnumText.ToPhaseState(r.GetString(3)));

    public static TaskItem Task(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        r.GetString(2),
        r.GetStringOrNull(3),
        r.GetInt64OrNull(4) is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
        EnumText.ToTaskState(r.GetString(5)),
        r.GetInt32(6),
        r.GetStringOrNull(7));

    public static LogEntry Log(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(2)),
        r.GetString(3),
        r.IsDBNull(4) ? null : r.GetInt64(4));

    public static TimeSlice Slice(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(2)),
        r.GetInt64OrNull(3) is { } end ? DateTimeOffset.FromUnixTimeSeconds(end) : null,
        r.GetStringOrNull(4));

    public static long? ToMinutes(TimeSpan? value) => value is { } v ? (long)Math.Round(v.TotalMinutes) : null;

    public static long ToUnix(DateTimeOffset value) => value.ToUnixTimeSeconds();

    /// <summary>Current time, truncated to whole seconds (the storage precision).</summary>
    public static DateTimeOffset Now(this TimeProvider clock)
        => DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());

    public static DateTimeOffset Truncate(DateTimeOffset value)
        => DateTimeOffset.FromUnixTimeSeconds(value.ToUnixTimeSeconds());

    public static string ValidateName(string name, string what)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new UnruhException($"{what} name must not be empty.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new UnruhException($"{what} name must not contain line breaks or control characters.");
        }

        return trimmed;
    }
}
