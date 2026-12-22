namespace UnruhTime.Tests;

public class ReportTests : IDisposable
{
    private readonly TestApp _t = new();

    public void Dispose() => _t.Dispose();

    [Fact]
    public void DayReportClipsAtMidnightAndSumsPerTask()
    {
        var phase = _t.App.Phases.GetDefault();
        var a = _t.App.Tasks.Add(phase.Id, "A");
        var b = _t.App.Tasks.Add(phase.Id, "B");
        _t.Clock.Now = _t.At(18, 0).AddDays(1);
        _t.App.Slices.Add(a.Id, _t.At(23, 0).AddDays(-1), _t.At(1, 0));
        _t.App.Slices.Add(b.Id, _t.At(9, 0), _t.At(12, 0));
        _t.App.Slices.Add(a.Id, _t.At(23, 30), _t.At(2, 0).AddDays(1));

        var report = _t.App.Reports.ForDay(new DateOnly(2027, 1, 4));

        Assert.Equal(["B", "A"], report.Rows.Select(r => r.Task.Name));
        Assert.Equal(TimeSpan.FromMinutes(90), report.Rows[1].OnDay);
        Assert.Equal(TimeSpan.FromMinutes(270), report.Rows[1].Total);
        Assert.Equal(TimeSpan.FromMinutes(270), report.TotalOnDay);
        Assert.Equal(_t.At(0, 0), report.Start);
        Assert.Equal(_t.At(0, 0).AddDays(1), report.End);
    }

    [Fact]
    public void DayReportCountsTheRunningSliceUpToNow()
    {
        var task = _t.App.Tasks.Add(_t.App.Phases.GetDefault().Id, "A");
        _t.App.Tracking.Start(task.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(25));

        var report = _t.App.Reports.ForDay(new DateOnly(2027, 1, 4));

        Assert.Equal(TimeSpan.FromMinutes(25), Assert.Single(report.Rows).OnDay);
    }

    [Fact]
    public void DayReportOfAnEmptyDay()
    {
        var report = _t.App.Reports.ForDay(new DateOnly(2027, 1, 3));

        Assert.Empty(report.Rows);
        Assert.Null(report.Start);
        Assert.Equal(TimeSpan.Zero, report.TotalOnDay);
    }
}
