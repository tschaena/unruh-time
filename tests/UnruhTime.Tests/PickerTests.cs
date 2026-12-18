using UnruhTime.Core;

namespace UnruhTime.Tests;

public class PickerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 11, 0, 0, TimeSpan.Zero);
    private readonly TestApp _t = new();

    [Fact]
    public void ParsesQueryEstimateAndStartTime()
    {
        var input = PickerInput.Parse("Fix login ~2h30m @10:30", Now, TimeZoneInfo.Utc);
        Assert.Equal("Fix login", input.Query);
        Assert.Equal(TimeSpan.FromMinutes(150), input.Planned);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 10, 30, 0, TimeSpan.Zero), input.At);
        Assert.Null(input.Error);
    }

    [Fact]
    public void ParsesRelativeStartTime()
    {
        var input = PickerInput.Parse("@-15m Meeting", Now, TimeZoneInfo.Utc);
        Assert.Equal("Meeting", input.Query);
        Assert.Equal(Now.AddMinutes(-15), input.At);
    }

    [Theory]
    [InlineData("Task ~abc")]
    [InlineData("Task @25:99")]
    [InlineData("Task @12:00")] // in the future
    public void ReportsInvalidSuffixes(string text)
        => Assert.NotNull(PickerInput.Parse(text, Now, TimeZoneInfo.Utc).Error);

    [Fact]
    public void LoneSymbolsStayInTheQuery()
        => Assert.Equal("Fix ~ @", PickerInput.Parse("Fix ~ @", Now, TimeZoneInfo.Utc).Query);

    [Fact]
    public void TimeInputUsesTheGivenZone()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus1", TimeSpan.FromHours(1), "plus1", "plus1");
        var at = TimeInput.Parse("10:30", Now, zone);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 9, 30, 0, TimeSpan.Zero), at.ToUniversalTime());
    }

    [Theory]
    [InlineData("API auth", "api auth", TaskMatcher.Exact)]
    [InlineData("API auth", "api", TaskMatcher.Prefix)]
    [InlineData("Write API docs", "api", TaskMatcher.WordPrefix)]
    [InlineData("Write API docs", "wr doc", TaskMatcher.AllWords)]
    [InlineData("Bugfixing", "fix", TaskMatcher.Contains)]
    public void RanksMatches(string name, string query, int expected)
        => Assert.Equal(expected, TaskMatcher.Score(name, query));

    [Fact]
    public void SubsequenceMatchesRankLowestAndMisses()
    {
        var score = TaskMatcher.Score("Settings page", "stpg");
        Assert.NotNull(score);
        Assert.True(score < TaskMatcher.Contains);
        Assert.Null(TaskMatcher.Score("Settings page", "xyz"));
    }

    [Fact]
    public void PickerListsOpenTasksOfActivePhasesDefaultFirstThenRecent()
    {
        var def = _t.App.Phases.GetDefault();
        var other = _t.App.Phases.Create("Other");
        var closed = _t.App.Phases.Create("Closed");
        var a = _t.App.Tasks.Add(def.Id, "A");
        var b = _t.App.Tasks.Add(def.Id, "B");
        var done = _t.App.Tasks.Add(def.Id, "Done");
        _t.App.Tasks.Update(done with { State = TaskState.Done });
        _t.App.Tasks.Add(other.Id, "X");
        _t.App.Tasks.Add(closed.Id, "Hidden");
        _t.App.Phases.Close("Closed");

        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(5));
        _t.App.Tracking.Start(b.Id); // B is the most recent
        _t.Clock.Advance(TimeSpan.FromMinutes(5));

        var names = _t.App.Tasks.ListForPicker().Select(p => p.Task.Name).ToList();
        Assert.Equal(["B", "A", "X"], names);
    }

    [Fact]
    public void TodayTotalIsClippedToTheDay()
    {
        var a = _t.App.Tasks.Add(_t.App.Phases.GetDefault().Id, "A");
        _t.Clock.Now = new DateTimeOffset(2027, 1, 3, 23, 0, 0, TimeSpan.Zero);
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Now = new DateTimeOffset(2027, 1, 4, 1, 30, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromMinutes(90), _t.App.Tracking.TodayForTask(a.Id));
        Assert.Equal("A", _t.App.Tracking.GetLast()!.Task.Name);
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        Assert.Null(_t.App.Settings.Get("x"));
        _t.App.Settings.SetDouble("x", 12.5);
        Assert.Equal(12.5, _t.App.Settings.GetDouble("x"));
        _t.App.Settings.SetBool("flag", false);
        Assert.False(_t.App.Settings.GetBool("flag", true));
        _t.App.Settings.Set("x", null);
        Assert.Null(_t.App.Settings.Get("x"));
    }

    public void Dispose() => _t.Dispose();
}
