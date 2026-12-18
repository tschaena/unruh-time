using UnruhTime.Core;

namespace UnruhTime.Tests;

/// <summary>A task given by name is found, reopened or created within the operation's transaction.</summary>
public class TaskRefTests : IDisposable
{
    private readonly TestApp _t = new();
    private readonly Phase _phase;
    private readonly TaskItem _a;

    public TaskRefTests()
    {
        _phase = _t.App.Phases.GetDefault();
        _a = _t.App.Tasks.Add(_phase.Id, "A");
        _t.Clock.Now = _t.At(18, 0);
    }

    private TaskItem? Find(string name) => _t.App.Tasks.List(_phase.Id, includeArchived: true).FirstOrDefault(t => t.Name == name);

    [Fact]
    public void FailedAddCreatesNoTaskAndCanBeRetried()
    {
        _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));

        Assert.Throws<UnruhException>(() => _t.App.Slices.Add(TaskRef.ByName("New"), _t.At(9, 30), _t.At(11, 0)));
        Assert.Null(Find("New"));

        var slice = _t.App.Slices.Add(TaskRef.ByName("New"), _t.At(10, 0), _t.At(11, 0));
        Assert.Equal(Find("New")!.Id, slice.TaskId);
    }

    [Fact]
    public void ByNameUsesAnExistingTaskCaseInsensitively()
    {
        var slice = _t.App.Slices.Add(TaskRef.ByName(" a "), _t.At(9, 0), _t.At(10, 0));
        Assert.Equal(_a.Id, slice.TaskId);
        Assert.Single(_t.App.Tasks.List(_phase.Id));
    }

    [Fact]
    public void ByNameReopensADoneTask()
    {
        _t.App.Tasks.Update(_a with { State = TaskState.Archived });

        var task = _t.App.Tasks.Ensure(TaskRef.ByName("A", TimeSpan.FromHours(2)));

        Assert.Equal(_a.Id, task.Id);
        Assert.Equal(TaskState.Open, _t.App.Tasks.Get(_a.Id).State);
        Assert.Equal(TimeSpan.FromHours(2), _t.App.Tasks.Get(_a.Id).Planned);
    }

    [Fact]
    public void UpdateChangesTimesAndTaskInOneTransaction()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        _t.App.Slices.Add(_a.Id, _t.At(11, 0), _t.At(12, 0));

        // overlapping new times: neither the times nor the task change, and no task is created
        Assert.Throws<UnruhException>(() => _t.App.Slices.Update(slice.Id, _t.At(9, 0), _t.At(11, 30), null, TaskRef.ByName("New")));
        Assert.Null(Find("New"));
        Assert.Equal(_a.Id, _t.App.Slices.Get(slice.Id).Slice.TaskId);

        _t.App.Slices.Update(slice.Id, _t.At(9, 0), _t.At(10, 30), "x", TaskRef.ByName("New"));
        var updated = _t.App.Slices.Get(slice.Id);
        Assert.Equal("New", updated.Task.Name);
        Assert.Equal(_t.At(10, 30), updated.Slice.End);
    }

    [Fact]
    public void SplitWithTheSameNewNameForBothPartsCreatesOneTask()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(12, 0));

        var (before, after) = _t.App.Slices.Split(slice.Id, _t.At(10, 0), TaskRef.ByName("New"), TaskRef.ByName("new"));

        Assert.Equal(before.TaskId, after.TaskId);
        Assert.Equal(Find("New")!.Id, before.TaskId);
    }

    [Fact]
    public void FailedSplitCreatesNoTask()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(12, 0));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Split(slice.Id, _t.At(13, 0), afterTaskId: TaskRef.ByName("New")));
        Assert.Null(Find("New"));
    }

    [Fact]
    public void FailedStartCreatesNoTask()
    {
        _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));

        Assert.Throws<UnruhException>(() => _t.App.Tracking.Start(TaskRef.ByName("New", TimeSpan.FromHours(1)), _t.At(9, 30)));
        Assert.Null(Find("New"));

        var started = _t.App.Tracking.Start(TaskRef.ByName("New", TimeSpan.FromHours(1)), _t.At(10, 0));
        var task = _t.App.Tasks.Get(started.TaskId);
        Assert.Equal(("New", TimeSpan.FromHours(1)), (task.Name, task.Planned!.Value));
    }

    [Fact]
    public void ReassignAndAbsenceAcceptANewName()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        _t.App.Slices.Reassign([slice.Id], TaskRef.ByName("Moved"));
        Assert.Equal("Moved", _t.App.Slices.Get(slice.Id).Task.Name);

        _t.App.Tracking.Start(_a.Id, _t.At(11, 0));
        _t.App.Absence.Resolve(
            new Absence(_t.At(12, 0), _t.At(13, 0), _a.Id, "A", AbsenceReason.Idle),
            AbsenceAction.Assign,
            assignTaskId: TaskRef.ByName("Lunch"));
        var lunch = Assert.Single(_t.App.Slices.OfTask(Find("Lunch")!.Id));
        Assert.Equal((_t.At(12, 0), _t.At(13, 0)), (lunch.Slice.Start, lunch.Slice.End!.Value));
    }

    [Fact]
    public void EmptyNameIsRejected() => Assert.Throws<UnruhException>(() => TaskRef.ByName("  "));

    public void Dispose() => _t.Dispose();
}

public class TimeInputAndFormatTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 18, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("930", 9, 30)]
    [InlineData("0930", 9, 30)]
    [InlineData("1730", 17, 30)]
    [InlineData("9:30", 9, 30)]
    public void ParsesTimesOfDay(string text, int hour, int minute)
    {
        Assert.Equal(new DateTimeOffset(2027, 1, 4, hour, minute, 0, TimeSpan.Zero), TimeInput.Parse(text, Now, TimeZoneInfo.Utc));
        Assert.True(TimeInput.TryParseOn(new DateOnly(2027, 1, 4), text, TimeZoneInfo.Utc, out var on));
        Assert.Equal(new DateTimeOffset(2027, 1, 4, hour, minute, 0, TimeSpan.Zero), on);
    }

    [Theory]
    [InlineData("960")]
    [InlineData("12345")]
    [InlineData("9a0")]
    public void RejectsInvalidTimes(string text) => Assert.False(TimeInput.TryParse(text, Now, TimeZoneInfo.Utc, out _));

    [Fact]
    public void ElapsedTimeOverADayKeepsAllHours()
        => Assert.Equal("25:30:00", Duration.FormatHms(TimeSpan.FromHours(25.5)));
}
