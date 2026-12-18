using UnruhTime.Core.Data;

namespace UnruhTime.Tests;

public class AppConfigTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "unruh-config-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void MissingFileGivesEmptyConfig() => Assert.Null(AppConfig.Load(_folder).DatabasePath);

    [Fact]
    public void SavesAndLoadsTheDatabasePath()
    {
        new AppConfig { DatabasePath = @"D:\Sync\unruh.db" }.Save(_folder);
        Assert.Equal(@"D:\Sync\unruh.db", AppConfig.Load(_folder).DatabasePath);
        Assert.Contains("databasePath", File.ReadAllText(AppConfig.FileIn(_folder)));
    }

    [Fact]
    public void BrokenFileGivesEmptyConfig()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(AppConfig.FileIn(_folder), "{ not json");
        Assert.Null(AppConfig.Load(_folder).DatabasePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
