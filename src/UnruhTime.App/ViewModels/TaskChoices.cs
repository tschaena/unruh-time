using UnruhTime.Core;

namespace UnruhTime.App.ViewModels;

/// <summary>A task offered in a task selection box.</summary>
public sealed record TaskChoice(long TaskId, string Display, string Name, bool InDefaultPhase)
{
    public override string ToString() => Display;
}

/// <summary>Builds and resolves the task lists of the dialogs (editable combo boxes: a new name creates a task).</summary>
public static class TaskChoices
{
    /// <summary>Open tasks of active phases, plus <paramref name="include"/> (e.g. the slice's current task) if missing.</summary>
    public static IReadOnlyList<TaskChoice> Load(UnruhApp app, TaskItem? include = null, long? exclude = null)
    {
        var list = app.Tasks.ListForPicker()
            .Select(p => new TaskChoice(p.Task.Id, p.Phase.IsDefault ? p.Task.Name : $"{p.Task.Name}  ·  {p.Phase.Name}", p.Task.Name, p.Phase.IsDefault))
            .ToList();

        if (include is not null && list.All(c => c.TaskId != include.Id))
        {
            var phase = app.Phases.List().First(p => p.Id == include.PhaseId);
            list.Insert(0, new TaskChoice(include.Id, phase.IsDefault ? include.Name : $"{include.Name}  ·  {phase.Name}", include.Name, phase.IsDefault));
        }

        return list.Where(c => c.TaskId != exclude).OrderBy(c => c.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Resolves the text of an editable task box: the selected item, an exact display or name match,
    /// or — if <paramref name="allowCreate"/> — a task of the default phase by name. Changes nothing:
    /// a task given by name is found, reopened or created by the operation it is passed to, in the same
    /// transaction, so a failed save leaves no new task behind.
    /// </summary>
    public static TaskRef Resolve(IReadOnlyList<TaskChoice> choices, object? selected, string text, bool allowCreate = true)
    {
        var t = text.Trim();
        if (selected is TaskChoice c && c.Display == t)
        {
            return c.TaskId;
        }

        var match = choices.FirstOrDefault(x => string.Equals(x.Display, t, StringComparison.OrdinalIgnoreCase))
                    ?? choices.FirstOrDefault(x => x.InDefaultPhase && string.Equals(x.Name, t, StringComparison.OrdinalIgnoreCase))
                    ?? choices.FirstOrDefault(x => string.Equals(x.Name, t, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match.TaskId;
        }

        if (t.Length == 0)
        {
            throw new UnruhException("Please choose a task.");
        }

        if (!allowCreate)
        {
            throw new UnruhException($"There is no task '{t}'.");
        }

        return TaskRef.ByName(t);
    }
}
