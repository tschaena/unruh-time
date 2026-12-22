using UnruhTime.Core;
using UnruhTime.Core.Services;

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

    [Fact]
    public void StartingTheSameTaskRightAfterStopResumesItsSlice()
    {
        var first = _t.App.Tracking.Start(_a.Id, _t.At(9, 0));
        _t.App.Tracking.Stop(_t.At(10, 0));
        var resumed = _t.App.Tracking.Start(_a.Id, _t.At(10, 0).AddSeconds(20));

        Assert.Equal(first.Id, resumed.Id);
        Assert.Equal(_t.At(9, 0), _t.App.Tracking.GetRunning()!.Slice.Start);
        Assert.Single(_t.App.Slices.OfTask(_a.Id));
    }

    [Fact]
    public void ResumeNeedsSameTaskAndShortGap()
    {
        _t.App.Tracking.Start(_a.Id, _t.At(9, 0));
        _t.App.Tracking.Stop(_t.At(10, 0));
        _t.App.Tracking.Start(_a.Id, _t.At(10, 1)); // 60 s > 30 s default
        Assert.Equal(2, _t.App.Slices.OfTask(_a.Id).Count);

        _t.App.Tracking.Start(_b.Id, _t.At(11, 0));
        _t.App.Tracking.Start(_a.Id, _t.At(11, 0).AddSeconds(5)); // B lies in between
        Assert.Equal(3, _t.App.Slices.OfTask(_a.Id).Count);

        _t.App.Settings.Set(ResumeSettings.GapKey, "0");
        _t.App.Tracking.Stop(_t.At(12, 0));
        _t.App.Tracking.Start(_a.Id, _t.At(12, 0).AddSeconds(1));
        Assert.Equal(4, _t.App.Slices.OfTask(_a.Id).Count);
        Assert.Throws<UnruhException>(() => ResumeSettings.ParseGap("601"));
    }

    [Fact]
    public void MergeJoinsSlicesOfOneTask()
    {
        var x = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0), "one");
        var y = _t.App.Slices.Add(_a.Id, _t.At(10, 0).AddSeconds(4), _t.At(11, 0), "two");
        var running = _t.App.Tracking.Start(_a.Id, _t.At(12, 0));
        var entry = _t.App.Log.Add(_a.Id, "in the running slice", sliceId: running.Id);

        var merged = _t.App.Slices.Merge([running.Id, y.Id, x.Id]);

        Assert.Equal(x.Id, merged.Id);
        Assert.Null(merged.End);
        Assert.Equal("one; two", merged.Note);
        var slices = _t.App.Slices.OfTask(_a.Id);
        Assert.Single(slices);
        Assert.Equal(x.Id, _t.App.Tracking.GetRunning()!.Slice.Id);
        Assert.Equal(x.Id, _t.App.Log.Get(entry.Id).Entry.SliceId);
    }

    [Fact]
    public void MergeRejectsOtherTasksAndForeignSlicesBetween()
    {
        var x = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        var b = _t.App.Slices.Add(_b.Id, _t.At(10, 0), _t.At(10, 30));
        var y = _t.App.Slices.Add(_a.Id, _t.At(10, 30), _t.At(11, 0));

        Assert.Throws<UnruhException>(() => _t.App.Slices.Merge([x.Id, y.Id]));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Merge([x.Id, b.Id]));
        Assert.Throws<UnruhException>(() => _t.App.Slices.Merge([x.Id]));
    }

    [Fact]
    public void ReassignJoinsNeighboursOfTheNewTask()
    {
        var x = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0), "one");
        var y = _t.App.Slices.Add(_b.Id, _t.At(10, 0), _t.At(11, 0), "two");
        _t.App.Slices.Add(_a.Id, _t.At(11, 0).AddSeconds(30), _t.At(12, 0));
        var far = _t.App.Slices.Add(_a.Id, _t.At(12, 1), _t.At(13, 0)); // gap of 60 s stays
        var entry = _t.App.Log.Add(_b.Id, "in the moved slice", sliceId: y.Id);

        _t.App.Slices.Reassign([y.Id], _a.Id);

        var slices = _t.App.Slices.OfTask(_a.Id);
        Assert.Equal([x.Id, far.Id], slices.Select(i => i.Slice.Id));
        Assert.Equal(_t.At(12, 0), slices[0].Slice.End);
        Assert.Equal("one; two", slices[0].Slice.Note);
        Assert.Equal(x.Id, _t.App.Log.Get(entry.Id).Entry.SliceId);
    }

    [Fact]
    public void ReassignKeepsTheRunningSliceRunningAndRespectsGapOff()
    {
        var x = _t.App.Slices.Add(_a.Id, _t.At(16, 0), _t.At(17, 0));
        var running = _t.App.Tracking.Start(_b.Id, _t.At(17, 0));
        _t.App.Settings.Set(ResumeSettings.GapKey, "0");
        _t.App.Slices.Reassign([running.Id], _a.Id);
        Assert.Equal(2, _t.App.Slices.OfTask(_a.Id).Count);

        _t.App.Settings.Set(ResumeSettings.GapKey, null);
        _t.App.Slices.Reassign([running.Id], _b.Id);
        _t.App.Slices.Reassign([running.Id], _a.Id);
        Assert.Equal(x.Id, _t.App.Tracking.GetRunning()!.Slice.Id);
        Assert.Equal(_t.At(16, 0), _t.App.Tracking.GetRunning()!.Slice.Start);
    }

    [Fact]
    public void UpdateAndSplitJoinNeighboursOfTheNewTask()
    {
        var x = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        var y = _t.App.Slices.Add(_b.Id, _t.At(10, 0), _t.At(11, 0));
        var updated = _t.App.Slices.Update(y.Id, y.Start, y.End, null, _a.Id);
        Assert.Equal(x.Id, updated.Id);

        _t.App.Slices.Add(_b.Id, _t.At(11, 0), _t.At(12, 0));
        var (before, after) = _t.App.Slices.Split(x.Id, _t.At(10, 30), afterTaskId: _b.Id);
        Assert.Equal(_t.At(10, 30), before.End);
        Assert.Equal(_t.At(10, 30), after.Start);
        Assert.Equal(_t.At(12, 0), after.End);
        Assert.Single(_t.App.Slices.OfTask(_b.Id));

        _t.App.Slices.Split(x.Id, _t.At(9, 30)); // same task: stays split
        Assert.Equal(2, _t.App.Slices.OfTask(_a.Id).Count);
    }

    public void Dispose() => _t.Dispose();
}
