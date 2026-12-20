using UnruhTime.Core.Data;
using UnruhTime.Core.IO;

namespace UnruhTime.Core.Services;

public enum ImportAction { Create, Update, Unchanged }

public sealed record ImportChange(ImportAction Action, ImportTask Task, TaskItem? Existing);

public sealed record ImportPlan(string PhaseName, bool CreatesPhase, IReadOnlyList<ImportChange> Changes)
{
    /// <summary>True if the phase becomes the default phase (it is not the default yet).</summary>
    public bool MakesDefault { get; init; }

    /// <summary>The previous default phase that is closed, if any.</summary>
    public string? ClosesPhase { get; init; }

    public int Count(ImportAction action) => Changes.Count(c => c.Action == action);
}

/// <summary>
/// How to import: <paramref name="Phase"/> overrides the phase in the file (it must exist);
/// <paramref name="MakeDefault"/> makes the target phase the default phase (true) or not (false); null leaves it
/// to the file (<c>"default": true</c>). <paramref name="ClosePrevious"/> then closes the phase that was the
/// default before.
/// </summary>
public sealed record ImportOptions(string? Phase = null, bool? MakeDefault = null, bool ClosePrevious = false);

/// <summary>
/// Imports tasks into a phase. Idempotent per task name: existing tasks are updated (planned time,
/// description), never duplicated. Empty fields in the file leave existing values unchanged.
/// </summary>
public sealed class ImportService(UnruhDatabase db, TimeProvider clock)
{
    /// <summary>What an import would do, without changing anything.</summary>
    public ImportPlan Preview(ImportFile file, string? phaseOverride = null)
        => Preview(file, new ImportOptions(phaseOverride));

    /// <summary>What an import would do, without changing anything.</summary>
    public ImportPlan Preview(ImportFile file, ImportOptions options)
    {
        using var s = db.Session();
        return BuildPlan(s, file, options);
    }

    /// <summary>Imports the file in one transaction and returns what was done.</summary>
    public ImportPlan Run(ImportFile file, string? phaseOverride = null)
        => Run(file, new ImportOptions(phaseOverride));

    /// <summary>Imports the file in one transaction and returns what was done.</summary>
    public ImportPlan Run(ImportFile file, ImportOptions options)
    {
        var now = clock.Now();
        using var s = db.Session();
        var plan = BuildPlan(s, file, options);

        var phase = plan.CreatesPhase
            ? PhaseService.Create(s, plan.PhaseName, now)
            : PhaseService.Resolve(s, plan.PhaseName);

        foreach (var change in plan.Changes)
        {
            switch (change.Action)
            {
                case ImportAction.Create:
                    var created = TaskService.Add(s, phase.Id, change.Task.Name, change.Task.Planned, change.Task.Description, now);
                    TagService.AddTags(s, created.Id, change.Task.Tags ?? []);
                    break;
                case ImportAction.Update:
                    var existing = change.Existing!;
                    TaskService.Update(s, existing with
                    {
                        Planned = change.Task.Planned ?? existing.Planned,
                        Description = change.Task.Description ?? existing.Description,
                    });
                    TagService.AddTags(s, existing.Id, change.Task.Tags ?? []);
                    break;
            }
        }

        if (plan.ClosesPhase is { } previous)
        {
            s.Exec("UPDATE phase SET status = 'closed' WHERE id = @id", ("@id", PhaseService.Resolve(s, previous).Id));
        }

        if (plan.MakesDefault)
        {
            PhaseService.SetDefault(s, phase.Id);
        }

        s.Commit();
        return plan;
    }

    private static ImportPlan BuildPlan(DbSession s, ImportFile file, ImportOptions options)
    {
        var phaseOverride = options.Phase;
        var phaseName = phaseOverride ?? file.Phase;
        Phase? phase = phaseName is null ? PhaseService.GetDefault(s) : PhaseService.Find(s, phaseName);

        // An explicit --phase must exist; a phase named in the file is created if missing.
        if (phase is null && phaseOverride is not null)
        {
            throw new UnruhException($"Phase '{phaseOverride}' does not exist. Create it with 'unruh phase create'.");
        }

        var changes = file.Tasks.Select(t =>
        {
            var existing = phase is null ? null : TaskService.FindExact(s, phase.Id, t.Name);
            if (existing is null)
            {
                return new ImportChange(ImportAction.Create, t, null);
            }

            var plannedChanges = t.Planned is not null && t.Planned != existing.Planned;
            var descriptionChanges = t.Description is not null && t.Description != existing.Description;
            var tagsChange = t.Tags is { Count: > 0 } wanted
                && wanted.Except(TagService.TagsOf(s, existing.Id).Select(g => g.Name), StringComparer.OrdinalIgnoreCase).Any();
            return new ImportChange(plannedChanges || descriptionChanges || tagsChange ? ImportAction.Update : ImportAction.Unchanged, t, existing);
        }).ToList();

        var wantsDefault = options.MakeDefault ?? file.MakeDefault;
        var makeDefault = wantsDefault && phase?.IsDefault != true;
        if (makeDefault && phase?.State == PhaseState.Closed)
        {
            throw new UnruhException($"'{phase.Name}' is closed and cannot be the default phase. Reopen it first.");
        }

        if (options.ClosePrevious && !wantsDefault)
        {
            throw new UnruhException("Closing the previous phase needs the imported phase to become the default phase.");
        }

        var closes = makeDefault && options.ClosePrevious ? PhaseService.GetDefault(s).Name : null;
        return new ImportPlan(phase?.Name ?? phaseName!, phase is null, changes) { MakesDefault = makeDefault, ClosesPhase = closes };
    }
}
