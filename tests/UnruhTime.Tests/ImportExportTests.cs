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
    public void ExportSlicesAsJson()
    {
        var phase = _t.App.Phases.GetDefault();
        var a = _t.App.Tasks.Add(phase.Id, "A");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(90));
        _t.App.Tracking.Stop();

        var json = _t.App.Export.Slices(phase.Id, ExportFormat.Json);

        Assert.Contains("\"task\": \"A\"", json);
        Assert.Contains("\"start\": \"2027-01-04T08:00:00+00:00\"", json);
        Assert.Contains("\"duration_hours\": 1.50", json);
    }

    // ---- default phase / close previous ----------------------------------------------------

    private const string WeekJson = """
        { "phase": "Week 52", "default": true, "tasks": [ { "name": "Ops", "planned": "5h" } ] }
        """;

    [Fact]
    public void JsonReadsDefaultFlagAtTopLevelOrInPhase()
    {
        Assert.True(ImportReader.ParseJson(WeekJson).MakeDefault);
        Assert.True(ImportReader.ParseJson("""{ "phase": { "name": "W", "default": true }, "tasks": [] }""").MakeDefault);
        Assert.False(ImportReader.ParseJson(Json).MakeDefault);
        Assert.Throws<UnruhException>(() => ImportReader.ParseJson("""{ "default": "yes", "tasks": [] }"""));
    }

    [Fact]
    public void ParseDetectsJsonAndCsv()
    {
        Assert.Equal("Week 52", ImportReader.Parse("\r\n  " + WeekJson).Phase);
        Assert.Equal("API auth", ImportReader.Parse("name;planned\nAPI auth;6h\n").Tasks[0].Name);
        Assert.Throws<UnruhException>(() => ImportReader.Parse("just some text"));
        Assert.Throws<UnruhException>(() => ImportReader.Parse("   "));
    }

    [Fact]
    public void DefaultFlagMakesThePhaseDefaultAndCanClosePrevious()
    {
        var before = _t.App.Phases.GetDefault();

        var preview = _t.App.Import.Preview(ImportReader.ParseJson(WeekJson), new ImportOptions(ClosePrevious: true));
        Assert.True(preview.MakesDefault);
        Assert.Equal(before.Name, preview.ClosesPhase);
        Assert.Null(_t.App.Phases.Find("Week 52"));

        var plan = _t.App.Import.Run(ImportReader.ParseJson(WeekJson), new ImportOptions(ClosePrevious: true));

        Assert.True(plan.MakesDefault);
        Assert.Equal("Week 52", _t.App.Phases.GetDefault().Name);
        Assert.Equal(PhaseState.Closed, _t.App.Phases.Resolve(before.Name).State);

        // Importing again changes nothing: the phase is already the default, nothing else is closed.
        var again = _t.App.Import.Preview(ImportReader.ParseJson(WeekJson), new ImportOptions(ClosePrevious: true));
        Assert.False(again.MakesDefault);
        Assert.Null(again.ClosesPhase);
    }

    [Fact]
    public void OptionsOverrideTheDefaultFlagOfTheFile()
    {
        var before = _t.App.Phases.GetDefault();

        var plan = _t.App.Import.Run(ImportReader.ParseJson(WeekJson), new ImportOptions(MakeDefault: false));
        Assert.False(plan.MakesDefault);
        Assert.Equal(before.Name, _t.App.Phases.GetDefault().Name);

        _t.App.Import.Run(ImportReader.ParseJson(Json), new ImportOptions(MakeDefault: true));
        Assert.Equal("Sprint 1", _t.App.Phases.GetDefault().Name);
        Assert.Equal(PhaseState.Active, _t.App.Phases.Resolve(before.Name).State);
    }

    [Fact]
    public void ClosePreviousNeedsDefaultAndClosedPhaseCannotBecomeDefault()
    {
        Assert.Throws<UnruhException>(() => _t.App.Import.Preview(ImportReader.ParseJson(Json), new ImportOptions(ClosePrevious: true)));

        _t.App.Phases.Create("Week 52");
        _t.App.Phases.Close("Week 52");
        Assert.Throws<UnruhException>(() => _t.App.Import.Run(ImportReader.ParseJson(WeekJson), new ImportOptions()));
        Assert.Empty(_t.App.Tasks.List(_t.App.Phases.Resolve("Week 52").Id));
    }

    [Fact]
    public void TagsAreImportedAddedAndExported()
    {
        _t.App.Import.Run(ImportReader.ParseCsv("name;tags\nTax;#steuer client-x\nPlain;\n"));
        var phase = _t.App.Phases.GetDefault();
        var tax = _t.App.Tasks.FindExact(phase.Id, "Tax")!;
        Assert.Equal(["client-x", "steuer"], _t.App.Tags.TagsOf(tax.Id).Select(g => g.Name));
        Assert.Empty(_t.App.Tags.TagsOf(_t.App.Tasks.FindExact(phase.Id, "Plain")!.Id));

        // a second import adds tags and keeps the existing ones
        var again = ImportReader.ParseJson("""{ "tasks": [ { "name": "Tax", "tags": ["extra", "STEUER"] } ] }""");
        Assert.Equal(1, _t.App.Import.Preview(again).Count(ImportAction.Update));
        _t.App.Import.Run(again);
        Assert.Equal(["client-x", "extra", "steuer"], _t.App.Tags.TagsOf(tax.Id).Select(g => g.Name));
        Assert.Equal(1, _t.App.Import.Preview(again).Count(ImportAction.Unchanged));

        var csv = _t.App.Export.Tasks(phase.Id, ExportFormat.Csv);
        Assert.Contains("client-x extra steuer", csv);
        var json = _t.App.Export.Tasks(phase.Id, ExportFormat.Json);
        Assert.Contains("\"client-x\"", json);
        Assert.Equal(2, _t.App.Import.Preview(ImportReader.ParseCsv(csv)).Count(ImportAction.Unchanged));
    }

    [Fact]
    public void InvalidTagsAreRejected()
        => Assert.Throws<UnruhException>(() => ImportReader.ParseJson("""[ { "name": "A", "tags": [1] } ]"""));

    public void Dispose() => _t.Dispose();
}
