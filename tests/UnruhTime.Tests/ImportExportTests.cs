using UnruhTime.Core;
using UnruhTime.Core.IO;
using UnruhTime.Core.Services;

namespace UnruhTime.Tests;

public class ImportExportTests : IDisposable
{
    private readonly TestApp _t = new();

    private const string Json = """
        {
          "phase": "Sprint 1",
          "tasks": [
            { "name": "API auth", "planned": "6h", "description": "OAuth" },
            { "name": "Docs", "planned": 1.5 },
            { "name": "Meetings" }
          ]
        }
        """;

    [Fact]
    public void JsonImportCreatesPhaseAndTasks()
    {
        var plan = _t.App.Import.Run(ImportReader.ParseJson(Json));

        Assert.True(plan.CreatesPhase);
        var phase = _t.App.Phases.Resolve("Sprint 1");
        var tasks = _t.App.Tasks.List(phase.Id);
        Assert.Equal(["API auth", "Docs", "Meetings"], tasks.Select(t => t.Name));
        Assert.Equal(TimeSpan.FromMinutes(90), tasks[1].Planned);
        Assert.Null(tasks[2].Planned);
    }

    [Fact]
    public void ImportIsIdempotentAndUpdatesChangedTasks()
    {
        _t.App.Import.Run(ImportReader.ParseJson(Json));
        var again = _t.App.Import.Run(ImportReader.ParseJson(Json));
        Assert.Equal(3, again.Count(ImportAction.Unchanged));

        var changed = ImportReader.ParseCsv("name,planned\nAPI auth,8h\nNew task,\n");
        var plan = _t.App.Import.Run(changed, "Sprint 1");

        Assert.Equal(1, plan.Count(ImportAction.Update));
        Assert.Equal(1, plan.Count(ImportAction.Create));
        var phase = _t.App.Phases.Resolve("Sprint 1");
        var auth = _t.App.Tasks.Resolve(phase.Id, "API auth");
        Assert.Equal(TimeSpan.FromHours(8), auth.Planned);
        Assert.Equal("OAuth", auth.Description); // empty field keeps the old value
    }

    [Fact]
    public void PreviewChangesNothing()
    {
        var plan = _t.App.Import.Preview(ImportReader.ParseJson(Json));
        Assert.Equal(3, plan.Count(ImportAction.Create));
        Assert.Null(_t.App.Phases.Find("Sprint 1"));
    }

    [Fact]
    public void ImportWithoutPhaseUsesDefaultPhase()
    {
        _t.App.Import.Run(ImportReader.ParseJson("""[ "One", { "name": "Two" } ]"""));
        Assert.Equal(2, _t.App.Tasks.List(_t.App.Phases.GetDefault().Id).Count);
    }

    [Fact]
    public void ExplicitPhaseMustExist()
        => Assert.Throws<UnruhException>(() => _t.App.Import.Run(ImportReader.ParseJson(Json), "Missing"));

    [Fact]
    public void CsvWithSemicolonsAndQuotes()
    {
        var file = ImportReader.ParseCsv("﻿Name;Planned;Description\r\n\"A; B\";2,5;\"say \"\"hi\"\"\"\r\nC;1:30;\r\n\r\n");
        Assert.Equal(2, file.Tasks.Count);
        Assert.Equal("A; B", file.Tasks[0].Name);
        Assert.Equal(TimeSpan.FromMinutes(150), file.Tasks[0].Planned);
        Assert.Equal("say \"hi\"", file.Tasks[0].Description);
        Assert.Equal(TimeSpan.FromMinutes(90), file.Tasks[1].Planned);
    }

    [Theory]
    [InlineData("planned\n2h")]                     // no name column
    [InlineData("name,planned\nA,abc")]             // invalid duration
    [InlineData("name\nA\na")]                      // duplicate (case-insensitive)
    public void InvalidCsvIsRejected(string csv)
        => Assert.Throws<UnruhException>(() => ImportReader.ParseCsv(csv));

    [Fact]
    public void ExportedTasksCanBeImportedAgain()
    {
        _t.App.Import.Run(ImportReader.ParseJson(Json));
        var phase = _t.App.Phases.Resolve("Sprint 1");
        var csv = _t.App.Export.Tasks(phase.Id, ExportFormat.Csv);

        var reimported = ImportReader.ParseCsv(csv);

        Assert.Equal("Sprint 1", reimported.Phase);
        Assert.Equal(TimeSpan.FromHours(6), reimported.Tasks[0].Planned);
        Assert.Equal(3, _t.App.Import.Preview(reimported).Count(ImportAction.Unchanged));
    }

    [Fact]
    public void ExportEntriesAsJson()
    {
        var phase = _t.App.Phases.GetDefault();
        var a = _t.App.Tasks.Add(phase.Id, "A");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(90));
        _t.App.Tracking.Stop();

        var json = _t.App.Export.Entries(phase.Id, ExportFormat.Json);

        Assert.Contains("\"task\": \"A\"", json);
        Assert.Contains("\"start\": \"2027-01-04T08:00:00+00:00\"", json);
        Assert.Contains("\"duration_hours\": 1.50", json);
    }

    public void Dispose() => _t.Dispose();
}
