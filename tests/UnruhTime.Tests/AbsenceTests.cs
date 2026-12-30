using UnruhTime.Core;

namespace UnruhTime.Tests;

public class AbsenceTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly (long, string, DateTimeOffset) Running = (1, "A", T0);

    private static DateTimeOffset At(int minutes) => T0.AddMinutes(minutes);

    [Fact]
    public void ReportsAbsenceWhenUserReturns()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        Assert.Null(tracker.Observe(At(10), TimeSpan.Zero, Running));          // active
        Assert.Null(tracker.Observe(At(16), TimeSpan.FromMinutes(6), Running)); // away since 9:10
        Assert.True(tracker.IsAway);
        Assert.Null(tracker.Observe(At(40), TimeSpan.FromMinutes(30), Running));

        // input at 9:45, seen at 9:45:05
        var absence = tracker.Observe(At(45).AddSeconds(5), TimeSpan.FromSeconds(5), Running);

        Assert.NotNull(absence);
        Assert.Equal(At(10), absence.From);
        Assert.Equal(At(45), absence.To);
        Assert.Equal(1, absence.TaskId);
        Assert.False(tracker.IsAway);
    }

    [Fact]
    public void ShortBreaksAndIdleWithoutTaskAreIgnored()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        Assert.Null(tracker.Observe(At(4), TimeSpan.FromMinutes(4), Running));
        Assert.Null(tracker.Observe(At(5), TimeSpan.Zero, Running));
        Assert.False(tracker.IsAway);

        Assert.Null(tracker.Observe(At(30), TimeSpan.FromMinutes(20), null));
        Assert.False(tracker.IsAway);
    }

    [Fact]
    public void AbsenceStartsNoEarlierThanTheSlice()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        var running = (1L, "A", At(20)); // started (e.g. via CLI) while the user was idle since 9:00
        tracker.Observe(At(30), TimeSpan.FromMinutes(30), running);
        var absence = tracker.Observe(At(40), TimeSpan.Zero, running);
        Assert.Equal(At(20), absence!.From);
    }

    [Fact]
    public void SleepIsDetectedFromTheGapBetweenObservations()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        Assert.Null(tracker.Observe(At(10), TimeSpan.FromSeconds(20), Running)); // last input 9:09:40
        // PC slept; woken at 10:30 with a key press, first observation 10:30:03
        var absence = tracker.Observe(At(30).AddSeconds(3), TimeSpan.FromSeconds(3), Running);

        Assert.NotNull(absence);
        Assert.Equal(At(10).AddSeconds(-20), absence.From);
        Assert.Equal(At(30), absence.To);
    }

    [Fact]
    public void SleepWithoutInputAfterWakingWaitsForTheReturn()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.Zero, Running);
        // woken by a timer at 10:30, nobody there yet: the last input is still from before the sleep
        Assert.Null(tracker.Observe(At(30), TimeSpan.FromMinutes(20), Running));
        Assert.True(tracker.IsAway);
        var absence = tracker.Observe(At(50), TimeSpan.Zero, Running);
        Assert.Equal((At(10), At(50)), (absence!.From, absence.To));
    }

    [Fact]
    public void LockedScreenCountsFullyEvenWithInputOnTheLockScreen()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.Zero, Running);
        tracker.Locked(At(10), 1);
        Assert.True(tracker.IsAway);
        // mouse moved at 9:14 to look at the lock screen: no "return" while locked
        Assert.Null(tracker.Observe(At(14), TimeSpan.Zero, Running));
        Assert.Null(tracker.Observe(At(15), TimeSpan.FromMinutes(1), Running));

        var absence = tracker.Unlocked(At(20), Running);

        Assert.Equal((At(10), At(20)), (absence!.From, absence.To));
        Assert.False(tracker.IsAway);
        Assert.Null(tracker.Observe(At(20).AddSeconds(5), TimeSpan.FromSeconds(5), Running)); // no second report
    }

    [Fact]
    public void ShortLockIsIgnored()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.Zero, Running);
        tracker.Locked(At(10), 1);
        Assert.Null(tracker.Unlocked(At(13), Running));
        Assert.False(tracker.IsAway);
    }

    [Fact]
    public void IdleTimeBeforeLockingCounts()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(16), TimeSpan.FromMinutes(6), Running); // idle since 9:10
        tracker.Locked(At(17), 1);                                   // then locked (e.g. automatically)
        var absence = tracker.Unlocked(At(18), Running);
        Assert.Equal((At(10), At(18)), (absence!.From, absence.To));
    }

    [Fact]
    public void SleepWhileLockedIsReportedOnce()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.Zero, Running);
        tracker.Locked(At(10), 1);
        // PC slept 9:11–9:59 (no observations), unlocked 10:00
        var absence = tracker.Unlocked(At(60), Running);
        Assert.Equal((At(10), At(60)), (absence!.From, absence.To));
        Assert.Null(tracker.Observe(At(60).AddSeconds(3), TimeSpan.FromSeconds(3), Running));
    }

    [Fact]
    public void UnlockWithoutInputDoesNotStartANewAbsence()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.Zero, Running);
        tracker.Locked(At(10), 1);
        tracker.Unlocked(At(30), Running); // e.g. face recognition: the last input is still from 9:10
        Assert.Null(tracker.Observe(At(31), TimeSpan.FromMinutes(21), Running));
        Assert.False(tracker.IsAway);
    }

    [Fact]
    public void LockWithoutRunningTaskOrSwitchedTaskIsNoAbsence()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Locked(At(10), null);
        Assert.Null(tracker.Unlocked(At(30), Running));

        tracker.Locked(At(40), 1);
        Assert.Null(tracker.Unlocked(At(50), (2, "B", At(45))));
    }

    [Fact]
    public void NoAbsenceIfTrackingChangedMeanwhile()
    {
        var tracker = new AbsenceTracker { Threshold = TimeSpan.FromMinutes(5) };
        tracker.Observe(At(10), TimeSpan.FromMinutes(10), Running);
        Assert.Null(tracker.Observe(At(30), TimeSpan.Zero, (2, "B", At(29))));
    }
}

public class AbsenceServiceTests : IDisposable
{
    private readonly TestApp _t = new();
    private readonly TaskItem _a;
    private readonly TaskItem _meeting;

    public AbsenceServiceTests()
    {
        var phase = _t.App.Phases.GetDefault();
        _a = _t.App.Tasks.Add(phase.Id, "A");
        _meeting = _t.App.Tasks.Add(phase.Id, "Meeting");
        _t.Clock.Now = _t.At(9, 0);
        _t.App.Tracking.Start(_a.Id);
        _t.Clock.Now = _t.At(11, 0);
    }

    private Absence Away(int fromH, int fromM, int toH, int toM)
        => new(_t.At(fromH, fromM), _t.At(toH, toM), _a.Id, "A", AbsenceReason.Idle);

    private IReadOnlyList<TimeSlice> SlicesOf(TaskItem task) => _t.App.Slices.OfTask(task.Id).Select(s => s.Slice).ToList();

    [Fact]
    public void KeepChangesNothing()
    {
        _t.App.Absence.Resolve(Away(10, 0, 10, 30), AbsenceAction.Keep);
        Assert.Single(SlicesOf(_a));
    }

    [Fact]
    public void DiscardCutsTheAbsenceAndResumes()
    {
        _t.App.Absence.Resolve(Away(10, 0, 10, 30), AbsenceAction.Discard, resume: true);

        var slices = SlicesOf(_a);
        Assert.Equal(2, slices.Count);
        Assert.Equal((_t.At(9, 0), _t.At(10, 0)), (slices[0].Start, slices[0].End!.Value));
        Assert.Equal(_t.At(10, 30), slices[1].Start);
        Assert.True(slices[1].IsRunning);
    }

    [Fact]
    public void DiscardWithoutResumeStopsAtTheAbsence()
    {
        _t.App.Absence.Resolve(Away(10, 0, 10, 30), AbsenceAction.Discard, resume: false);

        Assert.Null(_t.App.Tracking.GetRunning());
        var slice = Assert.Single(SlicesOf(_a));
        Assert.Equal(_t.At(10, 0), slice.End);
    }

    [Fact]
    public void AssignGivesTheAbsenceToAnotherTask()
    {
        _t.App.Absence.Resolve(Away(10, 0, 10, 30), AbsenceAction.Assign, resume: true, assignTaskId: _meeting.Id);

        var meeting = Assert.Single(SlicesOf(_meeting));
        Assert.Equal((_t.At(10, 0), _t.At(10, 30)), (meeting.Start, meeting.End!.Value));
        Assert.Equal(_a.Id, _t.App.Tracking.GetRunning()!.Task.Id);
        Assert.Equal(_t.At(10, 30), _t.App.Tracking.GetRunning()!.Slice.Start);
    }

    [Fact]
    public void WorkAfterTheAbsenceStaysWhenTheSliceHasEndedMeanwhile()
    {
        _t.App.Tracking.Stop(); // stopped at 11:00, after the absence
        _t.App.Absence.Resolve(Away(10, 0, 10, 30), AbsenceAction.Discard, resume: false);

        var slices = SlicesOf(_a);
        Assert.Equal(2, slices.Count);
        Assert.Equal((_t.At(10, 30), _t.At(11, 0)), (slices[1].Start, slices[1].End!.Value));
    }

    [Fact]
    public void AbsenceFromTheSliceStartReplacesTheWholeBeginning()
    {
        _t.App.Absence.Resolve(Away(9, 0, 9, 45), AbsenceAction.Assign, assignTaskId: _meeting.Id);

        var a = Assert.Single(SlicesOf(_a));
        Assert.Equal(_t.At(9, 45), a.Start);
        Assert.Single(SlicesOf(_meeting));
    }

    [Fact]
    public void AbsenceShortlyAfterAnUnansweredOneIsMerged()
    {
        var open = Away(10, 0, 10, 30) with { Reason = AbsenceReason.AppNotRunning };

        var merged = _t.App.Absence.Merge(open, Away(10, 31, 10, 45), _t.App.Tracking);

        Assert.Equal(Away(10, 0, 10, 45), merged);
        _t.App.Absence.Resolve(merged!, AbsenceAction.Discard);
        Assert.Equal(_t.At(10, 45), _t.App.Tracking.GetRunning()!.Slice.Start);
    }

    [Fact]
    public void AbsencesWithWorkInBetweenStaySeparate()
        => Assert.Null(_t.App.Absence.Merge(Away(10, 0, 10, 30), Away(10, 35, 10, 45), _t.App.Tracking));

    [Fact]
    public void AbsencesOfDifferentSlicesStaySeparate()
    {
        _t.Clock.Now = _t.At(10, 31);
        _t.App.Tracking.Stop();
        _t.Clock.Now = _t.At(10, 33);
        _t.App.Tracking.Start(_a.Id);
        Assert.Null(_t.App.Absence.Merge(Away(10, 0, 10, 30), Away(10, 33, 10, 45), _t.App.Tracking));
    }

    [Fact]
    public void AppNotRunningIsDetectedFromTheHeartbeat()
    {
        _t.Clock.Now = _t.At(10, 0);
        _t.App.Absence.Heartbeat();
        _t.Clock.Now = _t.At(10, 3);
        Assert.Null(_t.App.Absence.CheckAfterStart(_t.App.Tracking)); // under the threshold

        _t.Clock.Now = _t.At(12, 0);
        var absence = _t.App.Absence.CheckAfterStart(_t.App.Tracking);
        Assert.NotNull(absence);
        Assert.Equal(AbsenceReason.AppNotRunning, absence.Reason);
        Assert.Equal(_t.At(10, 0), absence.From);
        Assert.Equal(_t.At(12, 0), absence.To);
    }

    [Fact]
    public void HeartbeatBeforeTheSliceStartIsNoAbsence()
    {
        _t.Clock.Now = _t.At(8, 0);
        _t.App.Absence.Heartbeat(); // before the slice started at 9:00 (e.g. started via the CLI)
        _t.Clock.Now = _t.At(12, 0);
        Assert.Null(_t.App.Absence.CheckAfterStart(_t.App.Tracking));
    }

    [Fact]
    public void ThresholdComesFromTheSettings()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), _t.App.Absence.Threshold);
        _t.App.Settings.Set(AbsenceSettings.ThresholdKey, "10");
        Assert.Equal(TimeSpan.FromMinutes(10), _t.App.Absence.Threshold);
        Assert.Throws<UnruhException>(() => AbsenceSettings.ParseThreshold("0"));
    }

    public void Dispose() => _t.Dispose();
}
