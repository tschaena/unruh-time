using UnruhTime.Core;
using UnruhTime.Core.Services;

namespace UnruhTime.Tests;

public class TagTests : IDisposable
{
    private readonly TestApp _t = new();
    private readonly TaskItem _a;
    private readonly TaskItem _b;

    public TagTests()
    {
        var phase = _t.App.Phases.GetDefault();
        _a = _t.App.Tasks.Add(phase.Id, "Tax return");
        _b = _t.App.Tasks.Add(phase.Id, "Invoice");
    }

    public void Dispose() => _t.Dispose();

    private static string[] Names(IEnumerable<Tag> tags) => tags.Select(t => t.Name).ToArray();

    [Fact]
    public void SetTagsCreatesMissingTagsAndIgnoresHashAndCase()
    {
        _t.App.Tags.SetTags(_a.Id, ["#Taxes", "taxes", "client-x"]);

        Assert.Equal(["client-x", "Taxes"], Names(_t.App.Tags.TagsOf(_a.Id)));
        Assert.Equal(2, _t.App.Tags.List().Count);

        _t.App.Tags.SetTags(_a.Id, ["taxes"]);
        Assert.Equal(["Taxes"], Names(_t.App.Tags.TagsOf(_a.Id)));
        Assert.Empty(_t.App.Tags.TagsOf(_b.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("two words")]
    [InlineData("a,b")]
    public void InvalidNamesAreRejected(string name)
        => Assert.Throws<UnruhException>(() => _t.App.Tags.SetTags(_a.Id, [name]));

    [Fact]
    public void RenameChangesAllTasksAndRefusesATakenName()
    {
        _t.App.Tags.SetTags(_a.Id, ["steuer"]);
        _t.App.Tags.SetTags(_b.Id, ["steuer", "other"]);
        var tag = _t.App.Tags.Find("steuer")!;

        _t.App.Tags.Rename(tag.Id, "taxes");

        Assert.Equal(["taxes"], Names(_t.App.Tags.TagsOf(_a.Id)));
        Assert.Equal(["other", "taxes"], Names(_t.App.Tags.TagsOf(_b.Id)));
        Assert.Throws<UnruhException>(() => _t.App.Tags.Rename(tag.Id, "OTHER"));
        _t.App.Tags.Rename(tag.Id, "TAXES"); // only the case changes
    }

    [Fact]
    public void MergeMovesTasksWithoutDuplicates()
    {
        _t.App.Tags.SetTags(_a.Id, ["steuer"]);
        _t.App.Tags.SetTags(_b.Id, ["steuer", "steuern"]);
        var source = _t.App.Tags.Find("steuer")!;
        var target = _t.App.Tags.Find("steuern")!;

        _t.App.Tags.Merge(source.Id, target.Id);

        Assert.Equal(["steuern"], Names(_t.App.Tags.TagsOf(_a.Id)));
        Assert.Equal(["steuern"], Names(_t.App.Tags.TagsOf(_b.Id)));
        Assert.Null(_t.App.Tags.Find("steuer"));
        Assert.Throws<UnruhException>(() => _t.App.Tags.Merge(target.Id, target.Id));
    }

    [Fact]
    public void DeleteKeepsTasksAndTime()
    {
        _t.App.Tags.SetTags(_a.Id, ["x"]);
        _t.App.Tags.Delete(_t.App.Tags.Find("x")!.Id);

        Assert.Empty(_t.App.Tags.List());
        Assert.Equal("Tax return", _t.App.Tasks.Get(_a.Id).Name);
    }

    [Fact]
    public void ArchivedTagStaysOnTheTask()
    {
        _t.App.Tags.SetTags(_a.Id, ["old"]);
        var tag = _t.App.Tags.Find("old")!;

        _t.App.Tags.SetArchived(tag.Id, true);

        Assert.Empty(_t.App.Tags.List(includeArchived: false));
        Assert.True(_t.App.Tags.TagsOf(_a.Id).Single().Archived);
    }

    [Fact]
    public void MergingTasksUnitesTheirTags()
    {
        _t.App.Tags.SetTags(_a.Id, ["x", "y"]);
        _t.App.Tags.SetTags(_b.Id, ["y", "z"]);

        _t.App.Tasks.Merge(_a.Id, _b.Id);

        Assert.Equal(["x", "y", "z"], Names(_t.App.Tags.TagsOf(_b.Id)));
    }

    [Fact]
    public void DeletingATaskLeavesItsTags()
    {
        _t.App.Tags.SetTags(_a.Id, ["x"]);
        _t.App.Tasks.Delete(_a.Id);

        Assert.Equal(["x"], Names(_t.App.Tags.List()));
        Assert.Equal(0, _t.App.Tags.Summaries().Single().TaskCount);
    }

    [Fact]
    public void SummariesCountTasksAndTime()
    {
        _t.App.Tags.SetTags(_a.Id, ["x"]);
        _t.App.Tags.SetTags(_b.Id, ["x"]);
        Track(_a.Id, _t.At(8, 0), _t.At(9, 0));
        Track(_b.Id, _t.At(9, 0), _t.At(9, 30));

        var summary = _t.App.Tags.Summaries().Single();

        Assert.Equal(2, summary.TaskCount);
        Assert.Equal(TimeSpan.FromMinutes(90), summary.Tracked);
    }

    [Fact]
    public void WeeklyGroupsByWeekAndKeepsEmptyWeeks()
    {
        // 2027-01-04 is a Monday.
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        _t.App.Tags.SetTags(_b.Id, ["tax", "client"]);
        var other = _t.App.Tasks.Add(_t.App.Phases.GetDefault().Id, "Lunch");
        Track(_b.Id, _t.At(10, 0).AddDays(-14), _t.At(11, 0).AddDays(-14));
        Track(_a.Id, _t.At(8, 0), _t.At(10, 0));
        Track(other.Id, _t.At(12, 0), _t.At(12, 30));
        _t.Clock.Now = _t.At(18, 0).AddDays(2);

        var tax = _t.App.Tags.Find("tax")!;
        var client = _t.App.Tags.Find("client")!;
        var report = _t.App.Tags.Weekly([tax.Id, client.Id], weeks: 4);

        Assert.Equal(
            [new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4)],
            report.Weeks);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromHours(1), TimeSpan.Zero, TimeSpan.FromHours(2)],
            report.Series[0].PerWeek);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromHours(1), TimeSpan.Zero, TimeSpan.Zero],
            report.Series[1].PerWeek);
        Assert.Equal(TimeSpan.FromMinutes(30), report.Untagged[3]);
        Assert.Equal(TimeSpan.FromMinutes(150), report.Total[3]);
        // a task with several tags counts fully for each, so only Total is the overall figure
        Assert.Equal(TimeSpan.FromHours(1), report.Total[1]);
    }

    [Fact]
    public void WeeklySplitsASliceAtTheWeekBoundary()
    {
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        // Sunday 22:00 to Monday 02:00 (2027-01-04 is a Monday)
        Track(_a.Id, _t.At(22, 0).AddDays(-1), _t.At(2, 0));
        _t.Clock.Now = _t.At(12, 0);

        var report = _t.App.Tags.Weekly([_t.App.Tags.Find("tax")!.Id], weeks: 2);

        Assert.Equal([TimeSpan.FromHours(2), TimeSpan.FromHours(2)], report.Series[0].PerWeek);
    }

    [Fact]
    public void WeeklyCountsARunningSliceUpToNow()
    {
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        _t.Clock.Now = _t.At(8, 0);
        _t.App.Tracking.Start(_a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(45));

        var report = _t.App.Tags.Weekly([_t.App.Tags.Find("tax")!.Id], weeks: 1);

        Assert.Equal(TimeSpan.FromMinutes(45), report.Series[0].PerWeek[0]);
    }

    [Fact]
    public void TasksOfListsTasksWithPhaseAndTimeInAndBeyondTheWindow()
    {
        var project = _t.App.Phases.Create("Project");
        var c = _t.App.Tasks.Add(project.Id, "Audit");
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        _t.App.Tags.SetTags(c.Id, ["tax", "client"]);
        Track(c.Id, _t.At(10, 0).AddDays(-21), _t.At(11, 0).AddDays(-21)); // outside the last 2 weeks
        Track(_a.Id, _t.At(6, 0), _t.At(8, 0));
        Track(c.Id, _t.At(12, 0), _t.At(12, 30));
        Track(_b.Id, _t.At(13, 0), _t.At(14, 0)); // no tag
        _t.Clock.Now = _t.At(18, 0);

        var rows = _t.App.Tags.TasksOf([_t.App.Tags.Find("tax")!.Id], weeks: 2);

        Assert.Equal(2, rows.Count);
        var audit = rows.Single(r => r.Task.Id == c.Id);
        Assert.Equal("Project", audit.Phase.Name);
        Assert.Equal(["client", "tax"], Names(audit.Tags));
        Assert.Equal(TimeSpan.FromMinutes(30), audit.InPeriod);
        Assert.Equal(TimeSpan.FromMinutes(90), audit.Total);
        Assert.Equal(TimeSpan.FromHours(2), rows.Single(r => r.Task.Id == _a.Id).InPeriod);
        Assert.Empty(_t.App.Tags.TasksOf([], weeks: 2));
    }

    [Fact]
    public void RangeClipsSlicesToTheDaysAndKeepsPartialWeeks()
    {
        // 2027-01-04 is a Monday; the range starts on Wednesday 30 December.
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        Track(_a.Id, _t.At(8, 0).AddDays(-6), _t.At(9, 0).AddDays(-6)); // Tue 29 Dec, before the range
        Track(_a.Id, _t.At(8, 0).AddDays(-4), _t.At(10, 0).AddDays(-4)); // Thu 31 Dec
        Track(_a.Id, _t.At(8, 0).AddDays(1), _t.At(9, 0).AddDays(1));    // Tue 5 Jan, after the range
        _t.Clock.Now = _t.At(18, 0).AddDays(2);
        var tax = _t.App.Tags.Find("tax")!.Id;
        var from = new DateOnly(2026, 12, 30);
        var to = new DateOnly(2027, 1, 4);

        var report = _t.App.Tags.Weekly([tax], from, to);
        var rows = _t.App.Tags.TasksOf([tax], from, to);

        Assert.Equal([new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4)], report.Weeks);
        Assert.Equal([TimeSpan.FromHours(2), TimeSpan.Zero], report.Series[0].PerWeek);
        Assert.Equal(TimeSpan.FromHours(2), rows.Single().InPeriod);
        Assert.Equal(TimeSpan.FromHours(4), rows.Single().Total);
        Assert.Throws<UnruhException>(() => _t.App.Tags.Weekly([tax], to, from));
    }

    [Fact]
    public void TagStatsExportHasOneColumnPerTag()
    {
        _t.App.Tags.SetTags(_a.Id, ["tax"]);
        Track(_a.Id, _t.At(8, 0), _t.At(9, 30));
        _t.Clock.Now = _t.At(18, 0);
        var ids = new[] { _t.App.Tags.Find("tax")!.Id };

        var csv = _t.App.Export.TagStats(ids, 2, ExportFormat.Csv).Replace("\r\n", "\n").TrimEnd().Split('\n');
        Assert.Equal("week,tax,no_tag_hours,total_hours", csv[0].Replace(';', ','));
        Assert.Equal(3, csv.Length);
        Assert.Equal("2027-01-04,1.50,0.00,1.50", csv[2].Replace(';', ','));

        var json = _t.App.Export.TagStats(ids, 2, ExportFormat.Json);
        Assert.Contains("\"tax\": 1.50", json);
    }

    private void Track(long taskId, DateTimeOffset start, DateTimeOffset end)
    {
        _t.Clock.Now = start;
        _t.App.Tracking.Start(taskId);
        _t.Clock.Now = end;
        _t.App.Tracking.Stop();
    }
}
