using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnruhTime.Core.Data;

/// <summary>
/// Settings that cannot live in the database itself: where the database is. Stored as
/// <c>%LOCALAPPDATA%\UnruhTime\config.json</c>; read by the app and the command line.
/// </summary>
public sealed class AppConfig
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The folder of config.json and of the default database.</summary>
    public static string DefaultFolder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnruhTime");

    /// <summary>Path of the database file; null = default location.</summary>
    [JsonPropertyName("databasePath")]
    public string? DatabasePath { get; set; }

    public static string FileIn(string folder) => System.IO.Path.Combine(folder, "config.json");

    /// <summary>Reads the config; a missing or unreadable file gives an empty config.</summary>
    public static AppConfig Load(string? folder = null)
    {
        var file = FileIn(folder ?? DefaultFolder);
        try
        {
            return File.Exists(file)
                ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(file), Options) ?? new AppConfig()
                : new AppConfig();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppConfig();
        }
    }

    public void Save(string? folder = null)
    {
        folder ??= DefaultFolder;
        Directory.CreateDirectory(folder);
        File.WriteAllText(FileIn(folder), JsonSerializer.Serialize(this, Options));
    }
}
