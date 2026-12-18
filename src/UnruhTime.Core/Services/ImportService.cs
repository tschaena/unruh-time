using UnruhTime.Core.Data;
using UnruhTime.Core.IO;

namespace UnruhTime.Core.Services;

public enum ImportAction { Create, Update, Unchanged }

public sealed record ImportChange(ImportAction Action, ImportTask Task, TaskItem? Existing);

public sealed record ImportPlan(string PhaseName, bool CreatesPhase, IReadOnlyList<ImportChange> Changes)
{
    public int Count(ImportAction action) => Changes.Count(c => c.Action == action);
}

/// <summary>
/// Imports tasks into a phase. Idempotent per task name: existing tasks are updated (planned time,
/// description), never duplicated. Empty fields in the file leave existing values unchanged.
/// </summary>
public sealed class ImportService(UnruhDatabase db, TimeProvider clock)
{
    /// <summary>What an import would do, without changing anything.</summary>
    public ImportPlan Preview(ImportFile file, string? phaseOverride = null)
    {
        using var s = db.Session();
        return BuildPlan(s, file, phaseOverride);
    }

    /// <summary>Imports the file in one transaction and returns what was done.</summary>
    public ImportPlan Run(ImportFile file, string? phaseOverride = null)
    {
        var now = clock.Now();
        using var s = db.Session();
        var plan = BuildPlan(s, file, phaseOverride);

        var phase = plan.CreatesPhase
            ? PhaseService.Create(s, plan.PhaseName, now)
            : PhaseService.Resolve(s, plan.PhaseName);

        foreach (var change in plan.Changes)
        {
            switch (change.Action)
            {
                case ImportAction.Create:
                    TaskService.Add(s, phase.Id, change.Task.Name, change.Task.Planned, change.Task.Description, now);
                    break;
                case ImportAction.Update:
                    var existing = change.Existing!;
                    TaskService.Update(s, existing with
                    {
                        Planned = change.Task.Planned ?? existing.Planned,
                        Description = change.Task.Description ?? existing.Description,
                    });
                    break;
            }
        }

        s.Commit();
        return plan;
    }

    private static ImportPlan BuildPlan(DbSession s, ImportFile file, string? phaseOverride)
    {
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
            return new ImportChange(plannedChanges || descriptionChanges ? ImportAction.Update : ImportAction.Unchanged, t, existing);
        }).ToList();

        return new ImportPlan(phase?.Name ?? phaseName!, phase is null, changes);
    }
}
