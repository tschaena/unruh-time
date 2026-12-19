using UnruhTime.Core.Data;
using static UnruhTime.Core.Services.Mapping;

namespace UnruhTime.Core.Services;

public sealed class PhaseService(UnruhDatabase db, TimeProvider clock)
{
    public IReadOnlyList<Phase> List(bool includeClosed = true)
    {
        using var s = db.Session();
        return s.Query(
            $"SELECT {PhaseColumns} FROM phase {(includeClosed ? "" : "WHERE status = 'active'")} ORDER BY is_default DESC, created_utc DESC, id DESC",
            Mapping.Phase);
    }

    public Phase GetDefault()
    {
        using var s = db.Session();
        return GetDefault(s);
    }

    public Phase? Find(string name)
    {
        using var s = db.Session();
        return Find(s, name);
    }

    /// <summary>The phase with the given name, or the default phase if <paramref name="name"/> is null.</summary>
    public Phase Resolve(string? name)
    {
        using var s = db.Session();
        return Resolve(s, name);
    }

    public Phase Create(string name, bool makeDefault = false)
    {
        using var s = db.Session();
        var phase = Create(s, name, clock.Now());
        if (makeDefault)
        {
            phase = SetDefault(s, phase.Id);
        }

        s.Commit();
        return phase;
    }

    public Phase SetDefault(string name)
    {
        using var s = db.Session();
        var phase = SetDefault(s, Resolve(s, name).Id);
        s.Commit();
        return phase;
    }

    public Phase Close(string name)
    {
        using var s = db.Session();
        var phase = Resolve(s, name);
        if (phase.IsDefault)
        {
            throw new UnruhException(
                $"'{phase.Name}' is the default phase and cannot be closed. Set another default phase first.");
        }

        s.Exec("UPDATE phase SET status = 'closed' WHERE id = @id", ("@id", phase.Id));
        s.Commit();
        return phase with { State = PhaseState.Closed };
    }

    public Phase Reopen(string name)
    {
        using var s = db.Session();
        var phase = Resolve(s, name);
        s.Exec("UPDATE phase SET status = 'active' WHERE id = @id", ("@id", phase.Id));
        s.Commit();
        return phase with { State = PhaseState.Active };
    }

    /// <summary>What deleting a phase removes: its tasks and their tracked time (a running slice counts up to now).</summary>
    public PhaseContents Contents(string name)
    {
        using var s = db.Session();
        return Contents(s, Resolve(s, name), clock.Now());
    }

    /// <summary>
    /// Deletes a phase with all its tasks and time slices. Deleting the phase of the running task stops tracking.
    /// The default phase cannot be deleted.
    /// </summary>
    public PhaseContents Delete(string name)
    {
        using var s = db.Session();
        var phase = Resolve(s, name);
        if (phase.IsDefault)
        {
            throw new UnruhException(
                $"'{phase.Name}' is the default phase and cannot be deleted. Set another default phase first.");
        }

        var contents = Contents(s, phase, clock.Now());
        s.Exec("DELETE FROM phase WHERE id = @id", ("@id", phase.Id)); // tasks and slices cascade
        s.Commit();
        return contents;
    }

    private static PhaseContents Contents(DbSession s, Phase phase, DateTimeOffset now)
    {
        var tasks = Convert.ToInt32(s.Scalar("SELECT COUNT(*) FROM task WHERE phase_id = @id", ("@id", phase.Id)));
        var seconds = Convert.ToInt64(s.Scalar(
            """
            SELECT COALESCE(SUM(COALESCE(e.end_utc, @now) - e.start_utc), 0)
            FROM time_entry e JOIN task t ON t.id = e.task_id
            WHERE t.phase_id = @id
            """,
            ("@id", phase.Id), ("@now", ToUnix(now))));
        var running = Convert.ToInt32(s.Scalar(
            "SELECT COUNT(*) FROM time_entry e JOIN task t ON t.id = e.task_id WHERE t.phase_id = @id AND e.end_utc IS NULL",
            ("@id", phase.Id))) > 0;
        return new PhaseContents(phase, tasks, TimeSpan.FromSeconds(Math.Max(0, seconds)), running);
    }

    public Phase Rename(string oldName, string newName)
    {
        using var s = db.Session();
        var phase = Resolve(s, oldName);
        var name = ValidateName(newName, "Phase");
        var other = Find(s, name);
        if (other is not null && other.Id != phase.Id)
        {
            throw new UnruhException($"A phase named '{other.Name}' already exists.");
        }

        s.Exec("UPDATE phase SET name = @name WHERE id = @id", ("@name", name), ("@id", phase.Id));
        s.Commit();
        return phase with { Name = name };
    }

    internal static Phase GetDefault(DbSession s)
        => s.QuerySingle($"SELECT {PhaseColumns} FROM phase WHERE is_default = 1", Mapping.Phase)
           ?? throw new UnruhException("No default phase is set. Use 'unruh phase default <name>'.");

    internal static Phase? Find(DbSession s, string name)
        => s.QuerySingle($"SELECT {PhaseColumns} FROM phase WHERE name = @name", Mapping.Phase, ("@name", name.Trim()));

    internal static Phase Get(DbSession s, long id)
        => s.QuerySingle($"SELECT {PhaseColumns} FROM phase WHERE id = @id", Mapping.Phase, ("@id", id))
           ?? throw new UnruhException($"Phase {id} does not exist.");

    internal static Phase Resolve(DbSession s, string? name)
        => name is null
            ? GetDefault(s)
            : Find(s, name) ?? throw new UnruhException($"Phase '{name}' does not exist.");

    internal static Phase Create(DbSession s, string name, DateTimeOffset now)
    {
        name = ValidateName(name, "Phase");
        if (Find(s, name) is { } existing)
        {
            throw new UnruhException($"A phase named '{existing.Name}' already exists.");
        }

        var id = s.Insert(
            "INSERT INTO phase (name, is_default, status, created_utc) VALUES (@name, 0, 'active', @now)",
            ("@name", name), ("@now", ToUnix(now)));
        return new Phase(id, name, false, PhaseState.Active);
    }

    internal static Phase SetDefault(DbSession s, long id)
    {
        var phase = Get(s, id);
        if (phase.State == PhaseState.Closed)
        {
            throw new UnruhException($"'{phase.Name}' is closed and cannot be the default phase.");
        }

        s.Exec("UPDATE phase SET is_default = 0 WHERE is_default = 1");
        s.Exec("UPDATE phase SET is_default = 1 WHERE id = @id", ("@id", id));
        return phase with { IsDefault = true };
    }
}
