using System.Globalization;
using UnruhTime.Core.Data;

namespace UnruhTime.Core.Services;

/// <summary>Key/value settings stored in the database (window positions, preferences).</summary>
public sealed class SettingsService(UnruhDatabase db)
{
    public string? Get(string key)
    {
        using var s = db.Session();
        return s.Scalar("SELECT value FROM setting WHERE key = @key", ("@key", key)) as string;
    }

    public void Set(string key, string? value)
    {
        using var s = db.Session();
        if (value is null)
        {
            s.Exec("DELETE FROM setting WHERE key = @key", ("@key", key));
        }
        else
        {
            s.Exec(
                "INSERT INTO setting (key, value) VALUES (@key, @value) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                ("@key", key), ("@value", value));
        }

        s.Commit();
    }

    public bool GetBool(string key, bool fallback)
        => Get(key) is { } v && bool.TryParse(v, out var b) ? b : fallback;

    public void SetBool(string key, bool value) => Set(key, value ? "true" : "false");

    public double? GetDouble(string key)
        => Get(key) is { } v && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    public void SetDouble(string key, double value) => Set(key, value.ToString("R", CultureInfo.InvariantCulture));
}
