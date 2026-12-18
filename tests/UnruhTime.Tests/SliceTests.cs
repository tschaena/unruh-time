using UnruhTime.Core;

namespace UnruhTime.Tests;

public class SliceTests : IDisposable
{
    private readonly TestApp _t = new();
    private readonly TaskItem _a;
    private readonly TaskItem _b;

    public SliceTests()
    {
        var phase = _t.App.Phases.GetDefault();
        _a = _t.App.Tasks.Add(phase.Id, "A");
        _b = _t.App.Tasks.Add(phase.Id, "B");
        _t.Clock.Now = _t.At(18, 0);
    }

    [Fact]
    public void AddManualSlice()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 30), "  review ");
        Assert.Equal("review", slice.Note);
        Assert.Equal(TimeSpan.FromMinutes(90), _t.App.Reports.ActualsOfPhase(_a.PhaseId)[_a.Id]);
    }

    [Fact]
    public void AddRejectsOverlapFutureAndInvertedTimes()
    {
        _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Add(_b.Id, _t.At(9, 30), _t.At(11, 0)));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Add(_b.Id, _t.At(17, 0), _t.At(19, 0)));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Add(_b.Id, _t.At(12, 0), _t.At(11, 0)));
        _t.App.Slices.Add(_b.Id, _t.At(10, 0), _t.At(11, 0)); // touching is fine
    }

    [Fact]
    public void UpdateChangesTimesAndNote()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        _t.App.Slices.Update(slice.Id, _t.At(8, 45), _t.At(10, 15), "standup");

        var info = _t.App.Slices.Get(slice.Id);
        Assert.Equal(_t.At(8, 45), info.Slice.Start);
        Assert.Equal(_t.At(10, 15), info.Slice.End);
        Assert.Equal("standup", info.Slice.Note);
    }

    [Fact]
    public void OnlyTheRunningSliceMayStayOpen()
    {
        var done = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Update(done.Id, _t.At(9, 0), null, null));

        var running = _t.App.Tracking.Start(_b.Id, _t.At(17, 0));
        _t.App.Slices.Update(running.Id, _t.At(16, 30), null, "still going");
        Assert.Equal(_t.At(16, 30), _t.App.Tracking.GetRunning()!.Slice.Start);
    }

    [Fact]
    public void SplitAssignsThePartAfterToAnotherTask()
    {
        // forgot to switch: worked on A from 9 to 12, but switched to B at 10:30
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(12, 0), "x");

        var (before, after) = _t.App.Slices.Split(slice.Id, _t.At(10, 30), afterTaskId: _b.Id);

        Assert.Equal(_a.Id, before.TaskId);
        Assert.Equal(_t.At(10, 30), before.End);
        Assert.Equal(_b.Id, after.TaskId);
        Assert.Equal(_t.At(12, 0), after.End);
        Assert.Equal("x", after.Note);
        var actuals = _t.App.Reports.ActualsOfPhase(_a.PhaseId);
        Assert.Equal(TimeSpan.FromMinutes(90), actuals[_a.Id]);
        Assert.Equal(TimeSpan.FromMinutes(90), actuals[_b.Id]);
    }

    [Fact]
    public void SplittingTheRunningSliceKeepsTheSecondPartRunning()
    {
        var running = _t.App.Tracking.Start(_a.Id, _t.At(16, 0));
        _t.App.Slices.Split(running.Id, _t.At(17, 0), afterTaskId: _b.Id);

        var now = _t.App.Tracking.GetRunning()!;
        Assert.Equal(_b.Id, now.Task.Id);
        Assert.Equal(_t.At(17, 0), now.Slice.Start);
    }

    [Fact]
    public void SplitTimeMustBeInsideTheSlice()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Split(slice.Id, _t.At(9, 0)));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Split(slice.Id, _t.At(11, 0)));
    }

    [Fact]
    public void ReassignAndDeleteSeveralSlices()
    {
        var s1 = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        var s2 = _t.App.Slices.Add(_a.Id, _t.At(11, 0), _t.At(12, 0));

        _t.App.Slices.Reassign([s1.Id, s2.Id], _b.Id);
        Assert.Empty(_t.App.Slices.OfTask(_a.Id));
        Assert.Equal(2, _t.App.Slices.OfTask(_b.Id).Count);

        _t.App.Slices.Delete([s1.Id, s2.Id]);
        Assert.Empty(_t.App.Slices.OfTask(_b.Id));
    }

    [Fact]
    public void BetweenFindsSlicesOverlappingTheDay()
    {
        _t.App.Slices.Add(_a.Id, new DateTimeOffset(2027, 1, 3, 23, 0, 0, TimeSpan.Zero), _t.At(1, 0)); // crosses midnight
        _t.App.Slices.Add(_b.Id, _t.At(9, 0), _t.At(10, 0));
        _t.App.Slices.Add(_b.Id, new DateTimeOffset(2027, 1, 3, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 3, 10, 0, 0, TimeSpan.Zero));

        var (from, to) = _t.App.Slices.DayRange(new DateOnly(2027, 1, 4));
        var day = _t.App.Slices.Between(from, to);

        Assert.Equal(2, day.Count);
        Assert.Equal("A", day[0].Task.Name);
        Assert.Equal("B", day[1].Task.Name);
    }

    public void Dispose() => _t.Dispose();
}
