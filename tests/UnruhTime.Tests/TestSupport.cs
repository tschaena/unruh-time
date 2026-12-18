using Microsoft.Data.Sqlite;
using UnruhTime.Core;

namespace UnruhTime.Tests;

public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>A fresh database in a temp file, deleted on dispose.</summary>
public sealed class TestApp : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "unruh-tests", Guid.NewGuid().ToString("N"));

    public TestApp()
    {
        Clock = new FakeClock(new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero));
        App = new UnruhApp(Path.Combine(_dir, "test.db"), Clock);
    }

    public FakeClock Clock { get; }

    public UnruhApp App { get; }

    public DateTimeOffset At(int hour, int minute) => new(2027, 1, 4, hour, minute, 0, TimeSpan.Zero);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }
}
