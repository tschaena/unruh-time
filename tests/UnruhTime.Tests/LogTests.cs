using UnruhTime.Core;
using UnruhTime.Core.Services;

namespace UnruhTime.Tests;

public class LogTests : IDisposable
{
    private readonly TestApp _t = new();
    private readonly TaskItem _a;
    private readonly TaskItem _b;
    private static readonly DateOnly Day = new(2027, 1, 4);

    public LogTests()
    {
        var phase = _t.App.Phases.GetDefault();
        _a = _t.App.Tasks.Add(phase.Id, "API auth");
        _b = _t.App.Tasks.Add(phase.Id, "Settings page");
        _t.Clock.Now = _t.At(18, 0);
    }

    [Fact]
    public void MarkdownGroupsByTaskInOrderOfFirstEntry()
    {
        _t.App.Log.Add(_b.Id, "Sketched layout", _t.At(9, 0));
        _t.App.Log.Add(_a.Id, "Reviewed PR 42", _t.At(10, 0));
        _t.App.Log.Add(_b.Id, "  Wired up\r\nsave button ", _t.At(11, 0));
        _t.App.Log.Add(_a.Id, "Yesterday's entry", _t.At(9, 0).AddDays(-1));

        Assert.Equal(
            "- Settings page\n\t- Sketched layout\n\t- Wired up save button\n- API auth\n\t- Reviewed PR 42\n",
            _t.App.Log.Markdown(Day));
        Assert.Equal("", _t.App.Log.Markdown(Day.AddDays(1)));
    }

    [Fact]
    public void JournalLinkReplacesTheTaskName()
    {
        _t.App.Tasks.Update(_a with { JournalLink = " [[Projects/Alpha|Alpha]] " });
        Assert.Equal("Projects/Alpha|Alpha", _t.App.Tasks.Get(_a.Id).JournalLink);
        _t.App.Log.Add(_a.Id, "Done", _t.At(9, 0));

        Assert.Equal("- [[Projects/Alpha|Alpha]]\n\t- Done\n", _t.App.Log.Markdown(Day));

        _t.App.Tasks.Update(_t.App.Tasks.Get(_a.Id) with { JournalLink = "  " });
        Assert.Null(_t.App.Tasks.Get(_a.Id).JournalLink);
        Assert.Throws<UnruhException>(() => _t.App.Tasks.Update(_a with { JournalLink = "a]]b" }));
    }

    [Fact]
    public void AddToRunningNeedsARunningTask()
    {
        Assert.Throws<UnruhException>(() => _t.App.Log.AddToRunning("x"));
        _t.App.Tracking.Start(_b.Id);
        var info = _t.App.Log.AddToRunning("Fixed it");
        Assert.Equal(_b.Id, info.Task.Id);
        Assert.Equal(_t.Clock.Now, info.Entry.At);
    }

    [Fact]
    public void EmptyTextIsRejected()
        => Assert.Throws<UnruhException>(() => _t.App.Log.Add(_a.Id, " \n "));

    [Fact]
    public void UpdateMovesAndDeleteRemoves()
    {
        var e = _t.App.Log.Add(_a.Id, "Wrong task", _t.At(9, 0));
        _t.App.Log.Update(e.Id, "Right task", _t.At(9, 30), _b.Id);
        var info = Assert.Single(_t.App.Log.OfTask(_b.Id));
        Assert.Equal("Right task", info.Entry.Text);
        Assert.Equal(_t.At(9, 30), info.Entry.At);
        Assert.Empty(_t.App.Log.OfTask(_a.Id));

        _t.App.Log.Delete([e.Id]);
        Assert.Empty(_t.App.Log.OnDay(Day));
    }

    [Fact]
    public void AddByNameCreatesTheTask()
    {
        var e = _t.App.Log.Add(TaskRef.ByName("Hotfix"), "Patched");
        Assert.Equal("Hotfix", _t.App.Tasks.Get(e.TaskId).Name);
    }

    [Fact]
    public void EntriesFollowMergeAndDisappearWithTheTask()
    {
        _t.App.Log.Add(_a.Id, "One", _t.At(9, 0));
        _t.App.Tasks.Merge(_a.Id, _b.Id);
        Assert.Single(_t.App.Log.OfTask(_b.Id));

        _t.App.Tasks.Delete(_b.Id);
        Assert.Empty(_t.App.Log.OnDay(Day));
    }

    [Fact]
    public void EntryBelongsToTheSliceItWasWrittenIn()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        var inSlice = _t.App.Log.Add(_a.Id, "In the slice", _t.At(9, 30));
        var outside = _t.App.Log.Add(_a.Id, "Outside", _t.At(11, 0));
        var otherTask = _t.App.Log.Add(_b.Id, "Other task", _t.At(9, 30));

        Assert.Equal(slice.Id, inSlice.SliceId);
        Assert.Null(outside.SliceId);
        Assert.Null(otherTask.SliceId);
    }

    [Fact]
    public void AddToAGivenSliceAndMoveItOut()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(10, 0));
        var e = _t.App.Log.Add(_a.Id, "Done", null, slice.Id);
        Assert.Equal(slice.Id, e.SliceId);
        Assert.Equal(_t.At(9, 0), e.At); // now (18:00) is outside the slice: its start keeps the day
        Assert.Throws<UnruhException>(() => _t.App.Log.Add(_b.Id, "x", null, slice.Id));

        var moved = _t.App.Log.Update(e.Id, "Done", null, null, Day);
        Assert.Null(moved.SliceId);
        Assert.Equal(_t.At(9, 0), moved.At); // same day: time kept
        Assert.Null(Assert.Single(_t.App.Log.OnDay(Day)).Entry.SliceId);
    }

    [Fact]
    public void EntriesFollowTheirSliceOnReassignSplitAndDelete()
    {
        var slice = _t.App.Slices.Add(_a.Id, _t.At(9, 0), _t.At(11, 0));
        var early = _t.App.Log.Add(_a.Id, "Early", _t.At(9, 15));
        var late = _t.App.Log.Add(_a.Id, "Late", _t.At(10, 45));

        var (_, after) = _t.App.Slices.Split(slice.Id, _t.At(10, 0), afterTaskId: _b.Id);
        Assert.Equal(_a.Id, _t.App.Log.Get(early.Id).Entry.TaskId);
        Assert.Equal(slice.Id, _t.App.Log.Get(early.Id).Entry.SliceId);
        Assert.Equal(_b.Id, _t.App.Log.Get(late.Id).Entry.TaskId);
        Assert.Equal(after.Id, _t.App.Log.Get(late.Id).Entry.SliceId);

        _t.App.Slices.Reassign([slice.Id], _b.Id);
        Assert.Equal(_b.Id, _t.App.Log.Get(early.Id).Entry.TaskId);

        // the reassigned slice has joined the part after it
        _t.App.Slices.Delete([slice.Id]);
        var kept = _t.App.Log.Get(late.Id).Entry;
        Assert.Null(kept.SliceId);
        Assert.Equal("Late", kept.Text);
    }

    [Fact]
    public void QuickEntryGoesToTheRunningSliceOrTheLastTask()
    {
        Assert.Throws<UnruhException>(() => _t.App.Log.AddQuick("x"));
        var running = _t.App.Tracking.Start(_a.Id, _t.At(17, 0));
        var e = _t.App.Log.AddQuick("Working");
        Assert.Equal(running.Id, e.Entry.SliceId);

        _t.App.Tracking.Stop();
        var after = _t.App.Log.AddQuick("Afterwards");
        Assert.Equal(_a.Id, after.Task.Id);
        Assert.Null(after.Entry.SliceId);
    }

    [Fact]
    public void TasksWorkedOnAppearWithoutEntries()
    {
        var c = _t.App.Tasks.Add(_t.App.Phases.GetDefault().Id, "Meetings");
        _t.App.Slices.Add(c.Id, _t.At(8, 0), _t.At(8, 30));            // worked, nothing logged
        _t.App.Slices.Add(_a.Id, _t.At(10, 0), _t.At(11, 0));
        _t.App.Log.Add(_a.Id, "Reviewed PR 42", _t.At(10, 30));
        _t.App.Log.Add(_b.Id, "Sketched layout", _t.At(9, 0));          // logged, no time tracked
        _t.App.Slices.Add(c.Id, _t.At(9, 0).AddDays(-1), _t.At(9, 30).AddDays(-1)); // other day

        Assert.Equal(
            "- Meetings\n- Settings page\n\t- Sketched layout\n- API auth\n\t- Reviewed PR 42\n",
            _t.App.Log.Markdown(Day));
        Assert.Equal("- Meetings\n", _t.App.Log.Markdown(Day.AddDays(-1)));
    }

    [Fact]
    public void SliceOverMidnightCountsForBothDays()
    {
        _t.Clock.Now = _t.At(18, 0).AddDays(1);
        _t.App.Slices.Add(_a.Id, _t.At(23, 0), _t.At(1, 0).AddDays(1));
        Assert.Equal("- API auth\n", _t.App.Log.Markdown(Day));
        Assert.Equal("- API auth\n", _t.App.Log.Markdown(Day.AddDays(1)));
    }

    public void Dispose() => _t.Dispose();
}
