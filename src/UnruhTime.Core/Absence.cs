namespace UnruhTime.Core;

/// <summary>Why an absence was detected.</summary>
public enum AbsenceReason
{
    /// <summary>No keyboard or mouse input (also screen locked, sleep, hibernate).</summary>
    Idle,

    /// <summary>Unruh Time was not running while a task was being tracked.</summary>
    AppNotRunning,
}

/// <summary>A period without activity while <see cref="TaskName"/> was being tracked.</summary>
public sealed record Absence(DateTimeOffset From, DateTimeOffset To, long TaskId, string TaskName, AbsenceReason Reason)
{
    public TimeSpan Length => To - From;
}

/// <summary>What to do with an absence.</summary>
public enum AbsenceAction
{
    /// <summary>The time counts for the running task.</summary>
    Keep,

    /// <summary>The time is removed from the task.</summary>
    Discard,

    /// <summary>The time becomes a slice of another task.</summary>
    Assign,
}

/// <summary>Setting keys and defaults of the absence detection.</summary>
public static class AbsenceSettings
{
    public const string EnabledKey = "absence.enabled";
    public const string ThresholdKey = "absence.thresholdMinutes";
    public const string HeartbeatKey = "tracking.heartbeat";

    public static readonly TimeSpan DefaultThreshold = TimeSpan.FromMinutes(5);

    /// <summary>Parses a threshold in minutes (1–240).</summary>
    public static TimeSpan ParseThreshold(string text)
    {
        if (!double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
            || minutes < 1 || minutes > 240)
        {
            throw new UnruhException($"'{text}' is not a valid threshold. Use minutes between 1 and 240.");
        }

        return TimeSpan.FromMinutes(minutes);
    }
}

/// <summary>
/// Watches idle time and reports absences: call <see cref="Observe"/> regularly (e.g. every few
/// seconds) with the current time, the time since the last input and the running task.
/// </summary>
public sealed class AbsenceTracker
{
    private DateTimeOffset? _awaySince;
    private long? _awayTaskId;
    private (DateTimeOffset Seen, DateTimeOffset LastInput, long? TaskId)? _last;

    public TimeSpan Threshold { get; set; } = AbsenceSettings.DefaultThreshold;

    /// <summary>True while the user is away (idle longer than the threshold).</summary>
    public bool IsAway => _awaySince is not null;

    /// <summary>
    /// Returns an absence when the user comes back after being idle for at least the threshold
    /// while a task was running; otherwise null.
    /// </summary>
    /// <param name="running">The running task's id and name and the start of its slice; null if nothing runs.</param>
    public Absence? Observe(DateTimeOffset now, TimeSpan idle, (long TaskId, string TaskName, DateTimeOffset SliceStart)? running)
    {
        var lastInput = now - idle;
        var previous = _last;
        _last = (now, lastInput, running?.TaskId);

        if (_awaySince is null)
        {
            if (running is not { } r)
            {
                return null;
            }

            // Sleep / hibernate: no observation for longer than the threshold. Waking the PC with a key
            // makes the idle time small again, so the gap itself counts as absence from the last input before it.
            if (previous is { } p && p.TaskId == r.TaskId && now - p.Seen >= Threshold && idle < now - p.Seen)
            {
                _awaySince = p.LastInput > r.SliceStart ? p.LastInput : r.SliceStart;
                _awayTaskId = r.TaskId;
            }
            else if (idle >= Threshold)
            {
                _awaySince = lastInput > r.SliceStart ? lastInput : r.SliceStart;
                _awayTaskId = r.TaskId;
                return null;
            }
            else
            {
                return null;
            }
        }

        if (idle >= Threshold)
        {
            return null; // still away
        }

        // back: the absence lasted from the last input before it to the first input after it
        var from = _awaySince.Value;
        var taskId = _awayTaskId;
        _awaySince = null;
        _awayTaskId = null;

        // only if the same task is still running (stopping or switching meanwhile means someone acted)
        if (running is not { } current || current.TaskId != taskId)
        {
            return null;
        }

        var start = from > current.SliceStart ? from : current.SliceStart;
        return lastInput - start >= Threshold
            ? new Absence(start, lastInput, current.TaskId, current.TaskName, AbsenceReason.Idle)
            : null;
    }

    /// <summary>Forgets a pending away state (e.g. after tracking was stopped).</summary>
    public void Reset()
    {
        _awaySince = null;
        _awayTaskId = null;
    }
}
