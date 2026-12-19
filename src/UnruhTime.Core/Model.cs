namespace UnruhTime.Core;

public enum PhaseState { Active, Closed }

public enum TaskState { Open, Done, Archived }

public sealed record Phase(long Id, string Name, bool IsDefault, PhaseState State);

/// <summary>What a phase holds, e.g. to tell what deleting it removes.</summary>
public sealed record PhaseContents(Phase Phase, int TaskCount, TimeSpan Tracked, bool HasRunning);

public sealed record TaskItem(
    long Id,
    long PhaseId,
    string Name,
    string? Description,
    TimeSpan? Planned,
    TaskState State,
    int SortOrder,
    string? JournalLink = null);

/// <summary>
/// A log book line written for a task, e.g. "Reviewed PR 42". Exported as Markdown bullets for a daily journal.
/// <see cref="SliceId"/> is the time slice of the task in which it was done, if any; <see cref="At"/> gives
/// the day and the order of the entries.
/// </summary>
public sealed record LogEntry(long Id, long TaskId, DateTimeOffset At, string Text, long? SliceId = null);

public sealed record TimeSlice(long Id, long TaskId, DateTimeOffset Start, DateTimeOffset? End, string? Note)
{
    public bool IsRunning => End is null;

    public TimeSpan DurationAt(DateTimeOffset now) => (End ?? now) - Start;
}

/// <summary>
/// The task an operation applies to: an existing task, or a name typed by the user. A name is resolved
/// within the operation's transaction: an existing task of the default phase with that name is used
/// (and reopened if it is done or archived), otherwise a new task is created there. If the operation
/// fails, nothing is created.
/// </summary>
public sealed record TaskRef
{
    private TaskRef(long? id, string? name, TimeSpan? planned)
    {
        Id = id;
        Name = name;
        Planned = planned;
    }

    /// <summary>The id of an existing task; null for a task given by name.</summary>
    public long? Id { get; }

    /// <summary>The task name in the default phase; null for a task given by id.</summary>
    public string? Name { get; }

    /// <summary>Planned time for a task given by name (set when it is created, or updated if given).</summary>
    public TimeSpan? Planned { get; }

    public static TaskRef Existing(long id) => new(id, null, null);

    public static TaskRef ByName(string name, TimeSpan? planned = null)
        => string.IsNullOrWhiteSpace(name)
            ? throw new UnruhException("Please choose a task.")
            : new TaskRef(null, name.Trim(), planned);

    public static implicit operator TaskRef(long id) => Existing(id);
}

/// <summary>An error caused by user input or a violated rule; its message is shown to the user as is.</summary>
public sealed class UnruhException(string message) : Exception(message);

internal static class EnumText
{
    public static string ToDb(this PhaseState s) => s switch
    {
        PhaseState.Active => "active",
        PhaseState.Closed => "closed",
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    public static string ToDb(this TaskState s) => s switch
    {
        TaskState.Open => "open",
        TaskState.Done => "done",
        TaskState.Archived => "archived",
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    public static PhaseState ToPhaseState(string s) => s switch
    {
        "active" => PhaseState.Active,
        "closed" => PhaseState.Closed,
        _ => throw new InvalidDataException($"Unknown phase status '{s}'."),
    };

    public static TaskState ToTaskState(string s) => s switch
    {
        "open" => TaskState.Open,
        "done" => TaskState.Done,
        "archived" => TaskState.Archived,
        _ => throw new InvalidDataException($"Unknown task status '{s}'."),
    };
}
