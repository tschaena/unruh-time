namespace UnruhTime.Core;

public enum PhaseState { Active, Closed }

public enum TaskState { Open, Done, Archived }

public sealed record Phase(long Id, string Name, bool IsDefault, PhaseState State);

public sealed record TaskItem(
    long Id,
    long PhaseId,
    string Name,
    string? Description,
    TimeSpan? Planned,
    TaskState State,
    int SortOrder);

public sealed record TimeEntry(long Id, long TaskId, DateTimeOffset Start, DateTimeOffset? End, string? Note)
{
    public bool IsRunning => End is null;

    public TimeSpan DurationAt(DateTimeOffset now) => (End ?? now) - Start;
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
