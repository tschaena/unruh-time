using UnruhTime.Core;

namespace UnruhTime.Tests;

public class TrackingTests : IDisposable
{
    private readonly TestApp _t = new();

    private long PhaseId => _t.App.Phases.GetDefault().Id;

    [Fact]
    public void StartingAnotherTaskStopsTheRunningOne()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var b = _t.App.Tasks.Add(PhaseId, "B");

        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(30));
        _t.App.Tracking.Start(b.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(15));

        var running = _t.App.Tracking.GetRunning();
        Assert.Equal(b.Id, running!.Task.Id);
        var actuals = _t.App.Reports.ActualsOfPhase(PhaseId);
        Assert.Equal(TimeSpan.FromMinutes(30), actuals[a.Id]);
        Assert.Equal(TimeSpan.FromMinutes(15), actuals[b.Id]);
    }

    [Fact]
    public void StartingTheRunningTaskAgainChangesNothing()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var first = _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(5));
        var second = _t.App.Tracking.Start(a.Id);
        Assert.Equal(first.Id, second.Id);
        Assert.Single(_t.App.Tracking.EntriesOfPhase(PhaseId));
    }

    [Fact]
    public void RetroactiveSwitchCutsTheRunningEntry()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var b = _t.App.Tasks.Add(PhaseId, "B");
        _t.App.Tracking.Start(a.Id);                 // 08:00
        _t.Clock.Now = _t.At(11, 0);
        _t.App.Tracking.Start(b.Id, _t.At(10, 30));  // forgot to switch at 10:30

        var entries = _t.App.Tracking.EntriesOfPhase(PhaseId);
        Assert.Equal(2, entries.Count);
        Assert.Equal(_t.At(10, 30), entries[0].End);
        Assert.Equal(_t.At(10, 30), entries[1].Start);
        Assert.Null(entries[1].End);
    }

    [Fact]
    public void RetroactiveSwitchBeforeRunningStartIsRejected()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var b = _t.App.Tasks.Add(PhaseId, "B");
        _t.Clock.Now = _t.At(10, 0);
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Now = _t.At(11, 0);

        var ex = Assert.Throws<UnruhException>(() => _t.App.Tracking.Start(b.Id, _t.At(9, 0)));
        Assert.Contains("before the running entry started", ex.Message);
        Assert.Equal(a.Id, _t.App.Tracking.GetRunning()!.Task.Id);
    }

    [Fact]
    public void SwitchingAtTheStartOfTheRunningEntryReplacesIt()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var b = _t.App.Tasks.Add(PhaseId, "B");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(20));
        _t.App.Tracking.Start(b.Id, _t.At(8, 0));

        var entry = Assert.Single(_t.App.Tracking.EntriesOfPhase(PhaseId));
        Assert.Equal(b.Id, entry.TaskId);
    }

    [Fact]
    public void StartInTheFutureIsRejected()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        Assert.Throws<UnruhException>(() => _t.App.Tracking.Start(a.Id, _t.At(9, 0)));
    }

    [Fact]
    public void StartOverlappingAnEarlierEntryIsRejected()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        var b = _t.App.Tasks.Add(PhaseId, "B");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Now = _t.At(9, 0);
        _t.App.Tracking.Stop();
        _t.Clock.Now = _t.At(10, 0);

        var ex = Assert.Throws<UnruhException>(() => _t.App.Tracking.Start(b.Id, _t.At(8, 30)));
        Assert.Contains("overlaps", ex.Message);
        _t.App.Tracking.Start(b.Id, _t.At(9, 0)); // directly after is fine
    }

    [Fact]
    public void StopAtAGivenTime()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Now = _t.At(12, 0);

        var stopped = _t.App.Tracking.Stop(_t.At(11, 15));

        Assert.Equal(_t.At(11, 15), stopped!.End);
        Assert.Null(_t.App.Tracking.GetRunning());
        Assert.Null(_t.App.Tracking.Stop());
    }

    [Fact]
    public void StartingADoneTaskReopensIt()
    {
        var a = _t.App.Tasks.Add(PhaseId, "A");
        _t.App.Tasks.Update(a with { State = TaskState.Done });
        _t.App.Tracking.Start(a.Id);
        Assert.Equal(TaskState.Open, _t.App.Tasks.Get(a.Id).State);
    }

    public void Dispose() => _t.Dispose();
}
