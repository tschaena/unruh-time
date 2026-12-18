using Microsoft.Data.Sqlite;

namespace UnruhTime.Core.Data;

/// <summary>The SQLite database file. Creating an instance creates the file if needed and applies migrations.</summary>
public sealed class UnruhDatabase
{
    private readonly string _connectionString;

    public UnruhDatabase(string path, TimeProvider? clock = null)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 10,
        }.ToString();

        using var connection = OpenConnection();
        Migrations.Apply(connection, (clock ?? TimeProvider.System).GetUtcNow());
    }

    public string Path { get; }

    /// <summary>The standard location: %LOCALAPPDATA%\UnruhTime\unruh.db.</summary>
    public static string StandardPath => System.IO.Path.Combine(AppConfig.DefaultFolder, "unruh.db");

    /// <summary>
    /// The database to use without --db: the UNRUH_DB environment variable, else the path in
    /// config.json (set in the app's settings), else <see cref="StandardPath"/>.
    /// </summary>
    public static string DefaultPath
    {
        get
        {
            var fromEnv = Environment.GetEnvironmentVariable("UNRUH_DB");
            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return fromEnv;
            }

            return AppConfig.Load().DatabasePath is { Length: > 0 } configured ? configured : StandardPath;
        }
    }

    internal SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout = 10000;";
        cmd.ExecuteNonQuery();
        return connection;
    }

    /// <summary>Opens a connection with a write transaction. Dispose without <see cref="DbSession.Commit"/> rolls back.</summary>
    internal DbSession Session() => new(OpenConnection());
}
