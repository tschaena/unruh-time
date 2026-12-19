using UnruhTime.Core;

namespace UnruhTime.Tests;

public class PhaseAndTaskTests : IDisposable
{
    private readonly TestApp _t = new();

    [Fact]
    public void NewDatabaseHasADefaultPhase()
    {
        var phase = _t.App.Phases.GetDefault();
        Assert.Equal("Default", phase.Name);
        Assert.True(phase.IsDefault);
    }

    [Fact]
    public void SetDefaultMovesTheFlag()
    {
        _t.App.Phases.Create("Sprint 1", makeDefault: true);
        var phases = _t.App.Phases.List();
        Assert.Equal("Sprint 1", Assert.Single(phases, p => p.IsDefault).Name);
    }

    [Fact]
    public void DefaultPhaseCannotBeClosedAndClosedPhaseCannotBeDefault()
    {
        _t.App.Phases.Create("Old");
        Assert.Throws<UnruhException>(() => _t.App.Phases.Close("Default"));
        _t.App.Phases.Close("Old");
        Assert.Throws<UnruhException>(() => _t.App.Phases.SetDefault("Old"));
    }

    [Fact]
    public void PhaseAndTaskNamesAreUniqueIgnoringCase()
    {
        _t.App.Phases.Create("Sprint");
        Assert.Throws<UnruhException>(() => _t.App.Phases.Create("SPRINT"));

        var phase = _t.App.Phases.GetDefault();
        _t.App.Tasks.Add(phase.Id, "Write docs");
        Assert.Throws<UnruhException>(() => _t.App.Tasks.Add(phase.Id, " write DOCS "));
    }

    [Fact]
    public void ResolveFindsExactThenUniquePartialMatch()
    {
        var phase = _t.App.Phases.GetDefault();
        _t.App.Tasks.Add(phase.Id, "API");
        _t.App.Tasks.Add(phase.Id, "API auth");
        _t.App.Tasks.Add(phase.Id, "Settings page");

        Assert.Equal("API", _t.App.Tasks.Resolve(phase.Id, "api").Name);
        Assert.Equal("Settings page", _t.App.Tasks.Resolve(phase.Id, "sett").Name);
        Assert.Throws<UnruhException>(() => _t.App.Tasks.Resolve(phase.Id, "ap"));
        Assert.Throws<UnruhException>(() => _t.App.Tasks.Resolve(phase.Id, "nothing"));
    }

    [Fact]
    public void MergeMovesSlicesAndAddsPlannedTime()
    {
        var phase = _t.App.Phases.GetDefault();
        var a = _t.App.Tasks.Add(phase.Id, "A", TimeSpan.FromHours(1));
        var b = _t.App.Tasks.Add(phase.Id, "B", TimeSpan.FromHours(2));
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(40));
        _t.App.Tracking.Start(b.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(20));
        _t.App.Tracking.Stop();

        var merged = _t.App.Tasks.Merge(a.Id, b.Id);

        Assert.Equal(TimeSpan.FromHours(3), merged.Planned);
        Assert.Equal(TimeSpan.FromHours(1), _t.App.Reports.ActualsOfPhase(phase.Id)[b.Id]);
        Assert.Single(_t.App.Tasks.List(phase.Id));
    }

    [Fact]
    public void MoveToPhaseKeepsSlices()
    {
        var source = _t.App.Phases.GetDefault();
        var target = _t.App.Phases.Create("Next");
        var a = _t.App.Tasks.Add(source.Id, "A");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromMinutes(10));
        _t.App.Tracking.Stop();

        _t.App.Tasks.MoveToPhase(a.Id, target.Id);

        Assert.Empty(_t.App.Tasks.List(source.Id));
        Assert.Equal(TimeSpan.FromMinutes(10), _t.App.Reports.ActualsOfPhase(target.Id)[a.Id]);
    }

    [Fact]
    public void ReportComparesPlannedAndActual()
    {
        var phase = _t.App.Phases.GetDefault();
        var a = _t.App.Tasks.Add(phase.Id, "A", TimeSpan.FromHours(2));
        _t.App.Tasks.Add(phase.Id, "Unplanned");
        _t.App.Tracking.Start(a.Id);
        _t.Clock.Advance(TimeSpan.FromHours(3));  // still running: counts up to now

        var report = _t.App.Reports.ForPhase(phase.Id);

        var row = report.Rows.Single(r => r.Task.Name == "A");
        Assert.Equal(TimeSpan.FromHours(3), row.Actual);
        Assert.Equal(TimeSpan.FromHours(1), row.Difference);
        Assert.Equal(150, row.Percent!.Value, precision: 6);
        Assert.Null(report.Rows.Single(r => r.Task.Name == "Unplanned").Difference);
        Assert.Equal(TimeSpan.FromHours(2), report.TotalPlanned);
        Assert.Equal(TimeSpan.FromHours(3), report.TotalActual);
    }

    [Fact]
    public void FindExactFindsArchivedTasksIgnoringCase()
    {
        var phase = _t.App.Phases.GetDefault();
        var task = _t.App.Tasks.Add(phase.Id, "Meetings");
        _t.App.Tasks.Update(task with { State = TaskState.Archived });

        Assert.Equal(task.Id, _t.App.Tasks.FindExact(phase.Id, "  meetings ")!.Id);
        Assert.Null(_t.App.Tasks.FindExact(phase.Id, "Meet"));
    }

    [Fact]
    public void ClosedPhaseCanBeReopenedAndRenamed()
    {
        _t.App.Phases.Create("Sprint 1");
        _t.App.Phases.Close("Sprint 1");
        Assert.DoesNotContain(_t.App.Phases.List(includeClosed: false), p => p.Name == "Sprint 1");

        _t.App.Phases.Rename("Sprint 1", "Sprint 01");
        var reopened = _t.App.Phases.Reopen("Sprint 01");

        Assert.Equal(PhaseState.Active, reopened.State);
        Assert.Contains(_t.App.Phases.List(includeClosed: false), p => p.Name == "Sprint 01");
    }

    [Fact]
    public void DeletePhaseRemovesItsTasksAndSlices()
    {
        var phase = _t.App.Phases.Create("Sprint 1");
        var task = _t.App.Tasks.Add(phase.Id, "Coding");
        var other = _t.App.Tasks.Add(_t.App.Phases.GetDefault().Id, "Coding");
        _t.App.Tracking.Start(task.Id);
        _t.Clock.Advance(TimeSpan.FromHours(2));

        var contents = _t.App.Phases.Delete("Sprint 1");

        Assert.Equal(1, contents.TaskCount);
        Assert.Equal(TimeSpan.FromHours(2), contents.Tracked);
        Assert.True(contents.HasRunning);
        Assert.Null(_t.App.Phases.Find("Sprint 1"));
        Assert.Null(_t.App.Tracking.GetRunning());
        Assert.NotNull(_t.App.Tasks.FindExact(other.PhaseId, "Coding"));
    }

    [Fact]
    public void DefaultPhaseCannotBeDeleted()
    {
        var name = _t.App.Phases.GetDefault().Name;
        Assert.Throws<UnruhException>(() => _t.App.Phases.Delete(name));
    }

    public void Dispose() => _t.Dispose();
}
