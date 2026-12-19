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

    public void Dispose() => _t.Dispose();
}
