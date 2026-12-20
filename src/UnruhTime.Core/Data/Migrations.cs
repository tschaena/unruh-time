using Microsoft.Data.Sqlite;

namespace UnruhTime.Core.Data;

/// <summary>Schema migrations, tracked with PRAGMA user_version.</summary>
internal static class Migrations
{
    private static readonly string[] Steps =
    [
        // v1: initial schema. Times are Unix seconds (UTC).
        """
        CREATE TABLE phase (
            id          INTEGER PRIMARY KEY,
            name        TEXT    NOT NULL COLLATE NOCASE UNIQUE,
            is_default  INTEGER NOT NULL DEFAULT 0,
            status      TEXT    NOT NULL DEFAULT 'active',
            created_utc INTEGER NOT NULL
        );
        CREATE UNIQUE INDEX ix_phase_default ON phase(is_default) WHERE is_default = 1;

        CREATE TABLE task (
            id              INTEGER PRIMARY KEY,
            phase_id        INTEGER NOT NULL REFERENCES phase(id) ON DELETE CASCADE,
            name            TEXT    NOT NULL COLLATE NOCASE,
            description     TEXT,
            planned_minutes INTEGER,
            status          TEXT    NOT NULL DEFAULT 'open',
            sort_order      INTEGER NOT NULL DEFAULT 0,
            created_utc     INTEGER NOT NULL,
            UNIQUE (phase_id, name)
        );

        CREATE TABLE time_entry (
            id        INTEGER PRIMARY KEY,
            task_id   INTEGER NOT NULL REFERENCES task(id) ON DELETE CASCADE,
            start_utc INTEGER NOT NULL,
            end_utc   INTEGER,
            note      TEXT,
            CHECK (end_utc IS NULL OR end_utc > start_utc)
        );
        CREATE INDEX ix_entry_task  ON time_entry(task_id);
        CREATE INDEX ix_entry_start ON time_entry(start_utc);
        -- at most one running slice
        CREATE UNIQUE INDEX ix_entry_running ON time_entry((end_utc IS NULL)) WHERE end_utc IS NULL;

        CREATE TABLE setting (
            key   TEXT PRIMARY KEY,
            value TEXT
        );

        INSERT INTO phase (name, is_default, status, created_utc) VALUES ('Default', 1, 'active', @now);
        """,

        // v2: log book entries per task, and the journal link (e.g. an Obsidian note name) of a task.
        """
        ALTER TABLE task ADD COLUMN journal_link TEXT;

        CREATE TABLE log_entry (
            id      INTEGER PRIMARY KEY,
            task_id INTEGER NOT NULL REFERENCES task(id) ON DELETE CASCADE,
            at_utc  INTEGER NOT NULL,
            text    TEXT    NOT NULL
        );
        CREATE INDEX ix_log_task ON log_entry(task_id);
        CREATE INDEX ix_log_at   ON log_entry(at_utc);
        """,

        // v3: a log entry belongs to the time slice it was written in (if any), not to a time of day.
        """
        ALTER TABLE log_entry ADD COLUMN slice_id INTEGER REFERENCES time_entry(id) ON DELETE SET NULL;
        UPDATE log_entry SET slice_id = (
            SELECT e.id FROM time_entry e
            WHERE e.task_id = log_entry.task_id
              AND e.start_utc <= log_entry.at_utc
              AND (e.end_utc IS NULL OR e.end_utc > log_entry.at_utc)
            ORDER BY e.start_utc DESC LIMIT 1);
        CREATE INDEX ix_log_slice ON log_entry(slice_id);
        """,

        // v4: tags. Optional, many per task; renaming or merging a tag changes it for all its tasks.
        """
        CREATE TABLE tag (
            id       INTEGER PRIMARY KEY,
            name     TEXT    NOT NULL COLLATE NOCASE UNIQUE,
            archived INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE task_tag (
            task_id INTEGER NOT NULL REFERENCES task(id) ON DELETE CASCADE,
            tag_id  INTEGER NOT NULL REFERENCES tag(id)  ON DELETE CASCADE,
            PRIMARY KEY (task_id, tag_id)
        );
        CREATE INDEX ix_task_tag_tag ON task_tag(tag_id);
        """,
    ];

    public static int LatestVersion => Steps.Length;

    public static void Apply(SqliteConnection connection, DateTimeOffset now)
    {
        Execute(connection, "PRAGMA journal_mode = WAL;");

        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
        if (version > Steps.Length)
        {
            throw new UnruhException(
                $"The database was created by a newer version of Unruh Time (schema {version}, supported {Steps.Length}).");
        }

        for (var i = version; i < Steps.Length; i++)
        {
            using var tx = connection.BeginTransaction(deferred: false);
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Steps[i];
                cmd.Parameters.AddWithValue("@now", now.ToUnixTimeSeconds());
                cmd.ExecuteNonQuery();
            }

            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"PRAGMA user_version = {i + 1};";
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private static void Execute(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
