using System.Globalization;
using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

/// <summary>Settings, heartbeat and resolution of absences.</summary>
public sealed class AbsenceService(UnruhDatabase db, TimeProvider clock, SettingsService settings)
{
    public bool Enabled => settings.GetBool(AbsenceSettings.EnabledKey, true);

    public TimeSpan Threshold
    {
        get
        {
            var text = settings.Get(AbsenceSettings.ThresholdKey);
            try
            {
                return text is null ? AbsenceSettings.DefaultThreshold : AbsenceSettings.ParseThreshold(text);
            }
            catch (UnruhException)
            {
                return AbsenceSettings.DefaultThreshold;
            }
        }
    }

    /// <summary>Records that the app is running and the user is active (written about once a minute).</summary>
    public void Heartbeat()
        => settings.Set(AbsenceSettings.HeartbeatKey, clock.Now().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// At app start: if a task was being tracked while the app was not running (last heartbeat
    /// older than the threshold and after the slice started), returns that period as an absence.
    /// </summary>
    public Absence? CheckAfterStart(TrackingService tracking)
    {
        if (!Enabled || tracking.GetRunning() is not { } running
            || settings.Get(AbsenceSettings.HeartbeatKey) is not { } text
            || !long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix))
        {
            return null;
        }

        var heartbeat = DateTimeOffset.FromUnixTimeSeconds(unix);
        var now = clock.Now();

        // A slice started after the last heartbeat (e.g. with "unruh start") gives no evidence of absence.
        if (heartbeat < running.Slice.Start || now - heartbeat < Threshold)
        {
            return null;
        }

        return new Absence(heartbeat, now, running.Task.Id, running.Task.Name, AbsenceReason.AppNotRunning);
    }

    /// <summary>
    /// Joins an absence that is still waiting for an answer with the one that followed it, so the user
    /// is asked once. Returns null if they must stay separate: another task or slice, or the user was
    /// back for at least the threshold in between (that may have been work).
    /// </summary>
    public Absence? Merge(Absence open, Absence next, TrackingService tracking)
    {
        if (next.TaskId != open.TaskId || next.From - open.To >= Threshold
            || tracking.GetRunning() is not { } running
            || running.Task.Id != open.TaskId || running.Slice.Start > open.From)
        {
            return null;
        }

        return open with
        {
            To = next.To > open.To ? next.To : open.To,
            TaskName = next.TaskName,
            Reason = next.Reason == open.Reason ? open.Reason : AbsenceReason.Idle,
        };
    }

    /// <summary>
    /// Applies the user's answer. The slice of the absent task that covers <see cref="Absence.From"/>
    /// is cut: the part before stays; the absent period is dropped (<see cref="AbsenceAction.Discard"/>)
    /// or given to <paramref name="assignTaskId"/>; the part after the absence stays if the slice had
    /// already ended, or — if it is still running — keeps running when <paramref name="resume"/> is set.
    /// </summary>
    public void Resolve(Absence absence, AbsenceAction action, bool resume = true, TaskRef? assignTaskId = null)
    {
        if (action == AbsenceAction.Keep)
        {
            return;
        }

        var now = clock.Now();
        using var s = db.Session();
        var slice = s.QuerySingle(
                $"""
                SELECT {SliceColumns} FROM time_entry
                WHERE task_id = @task AND start_utc <= @from AND (end_utc IS NULL OR end_utc > @from)
                """,
                Mapping.Slice,
                ("@task", absence.TaskId), ("@from", ToUnix(absence.From)))
            ?? throw new UnruhException($"The time slice of '{absence.TaskName}' from that time no longer exists; nothing was changed.");

        var from = Truncate(absence.From);
        var end = slice.End ?? now;
        var to = Truncate(absence.To) < end ? Truncate(absence.To) : end;
        if (to <= from)
        {
            return;
        }

        long? assignTo = null;
        if (action == AbsenceAction.Assign)
        {
            if (assignTaskId is null)
            {
                throw new UnruhException("Please choose the task the time belongs to.");
            }

            assignTo = TaskService.Resolve(s, assignTaskId, now).Id;
        }

        s.Exec("DELETE FROM time_entry WHERE id = @id", ("@id", slice.Id));

        if (from > slice.Start)
        {
            Insert(s, slice.TaskId, slice.Start, from, slice.Note);
        }

        if (action == AbsenceAction.Assign)
        {
            Insert(s, assignTo!.Value, from, to, null);
        }

        if (slice.End is { } e && to < e)
        {
            Insert(s, slice.TaskId, to, e, slice.Note); // the slice had ended later: that work stays
        }
        else if (slice.IsRunning && resume)
        {
            Insert(s, slice.TaskId, to, null, slice.Note); // keeps running from the return
        }

        s.Commit();
    }

    private static void Insert(DbSession s, long taskId, DateTimeOffset start, DateTimeOffset? end, string? note)
        => s.Insert(
            "INSERT INTO time_entry (task_id, start_utc, end_utc, note) VALUES (@task, @start, @end, @note)",
            ("@task", taskId), ("@start", ToUnix(start)), ("@end", end is { } e ? ToUnix(e) : null), ("@note", note));
}
