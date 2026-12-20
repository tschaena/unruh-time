using System.CommandLine;
using System.Globalization;
using System.Text;
using UnruhTime.Core;
using UnruhTime.Core.IO;
using UnruhTime.Core.Services;

namespace UnruhTime.Cli;

public static class Program
{
    private static readonly Option<string?> DbOption = new("--db")
    {
        Description = "Path of the database file (default: %LOCALAPPDATA%\\UnruhTime\\unruh.db or $UNRUH_DB).",
        Recursive = true,
    };

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var root = new RootCommand("Unruh Time — plan tasks in phases, track time, compare planned vs. actual.")
        {
            DbOption,
            PhaseCommand(),
            TaskCommand(),
            TagCommand(),
            ImportCommand(),
            ExportCommand(),
            ReportCommand(),
            StartCommand(),
            StopCommand(),
            StatusCommand(),
            LogCommand(),
            ConfigCommand(),
        };
        return root.Parse(args).Invoke();
    }

    // ---- phase ---------------------------------------------------------------------------

    private static Command PhaseCommand()
    {
        var cmd = new Command("phase", "Manage planning phases.");

        var list = new Command("list", "List all phases.");
        list.SetAction(Run((app, _) =>
        {
            var phases = app.Phases.List();
            Table.Print(
                ["", "Phase", "Status", "Tasks", "Planned", "Actual"],
                phases.Select(p =>
                {
                    var report = app.Reports.ForPhase(p.Id);
                    return new[]
                    {
                        p.IsDefault ? "*" : "",
                        p.Name,
                        p.State.ToString().ToLowerInvariant(),
                        report.Rows.Count.ToString(CultureInfo.InvariantCulture),
                        Duration.FormatHm(report.TotalPlanned),
                        Duration.FormatHm(report.TotalActual),
                    };
                }),
                rightAligned: [3, 4, 5]);
            Console.WriteLine("* = default phase");
        }));

        var nameArg = new Argument<string>("name") { Description = "Phase name." };
        var defaultOpt = new Option<bool>("--default") { Description = "Make it the default phase." };
        var create = new Command("create", "Create a phase.") { nameArg, defaultOpt };
        create.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Create(r.GetRequiredValue(nameArg), r.GetValue(defaultOpt));
            Console.WriteLine($"Created phase '{phase.Name}'{(phase.IsDefault ? " (default)" : "")}.");
        }));

        var defaultName = new Argument<string>("name") { Description = "Phase name." };
        var setDefault = new Command("default", "Set the default phase (new tasks go there).") { defaultName };
        setDefault.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.SetDefault(r.GetRequiredValue(defaultName));
            Console.WriteLine($"'{phase.Name}' is now the default phase.");
        }));

        var closeName = new Argument<string>("name") { Description = "Phase name." };
        var close = new Command("close", "Close a phase (its report stays available).") { closeName };
        close.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Close(r.GetRequiredValue(closeName));
            Console.WriteLine($"Closed phase '{phase.Name}'.");
        }));

        var reopenName = new Argument<string>("name") { Description = "Phase name." };
        var reopen = new Command("reopen", "Reopen a closed phase.") { reopenName };
        reopen.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Reopen(r.GetRequiredValue(reopenName));
            Console.WriteLine($"Reopened phase '{phase.Name}'.");
        }));

        var oldName = new Argument<string>("old") { Description = "Current name." };
        var newName = new Argument<string>("new") { Description = "New name." };
        var rename = new Command("rename", "Rename a phase.") { oldName, newName };
        rename.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Rename(r.GetRequiredValue(oldName), r.GetRequiredValue(newName));
            Console.WriteLine($"Renamed phase to '{phase.Name}'.");
        }));

        var deleteName = new Argument<string>("name") { Description = "Phase name." };
        var yesOpt = new Option<bool>("--yes") { Description = "Delete even if the phase has tasks or tracked time." };
        var delete = new Command("delete", "Delete a phase with all its tasks and time slices.") { deleteName, yesOpt };
        delete.SetAction(Run((app, r) =>
        {
            var name = r.GetRequiredValue(deleteName);
            var contents = app.Phases.Contents(name);
            if (contents.TaskCount > 0 && !r.GetValue(yesOpt))
            {
                throw new UnruhException(
                    $"'{contents.Phase.Name}' has {contents.TaskCount} task(s) with {Duration.FormatHm(contents.Tracked)} tracked. "
                    + "Add --yes to delete them too, or close the phase instead.");
            }

            var deleted = app.Phases.Delete(name);
            Console.WriteLine(
                $"Deleted phase '{deleted.Phase.Name}' ({deleted.TaskCount} task(s), {Duration.FormatHm(deleted.Tracked)} tracked)"
                + (deleted.HasRunning ? "; tracking stopped." : "."));
        }));

        cmd.Add(list);
        cmd.Add(create);
        cmd.Add(setDefault);
        cmd.Add(close);
        cmd.Add(reopen);
        cmd.Add(rename);
        cmd.Add(delete);
        return cmd;
    }

    // ---- task ----------------------------------------------------------------------------

    private static Command TaskCommand()
    {
        var cmd = new Command("task", "Manage tasks.");

        var phaseOpt = PhaseOption();
        var allOpt = new Option<bool>("--all") { Description = "Include archived tasks." };
        var list = new Command("list", "List the tasks of a phase.") { phaseOpt, allOpt };
        list.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(phaseOpt));
            var running = app.Tracking.GetRunning();
            var actuals = app.Reports.ActualsOfPhase(phase.Id);
            var tasks = app.Tasks.List(phase.Id, r.GetValue(allOpt));
            var tagsByTask = app.Tags.TagsByTask();
            Console.WriteLine($"Phase: {phase.Name}{(phase.IsDefault ? " (default)" : "")}");
            Table.Print(
                ["", "Task", "Planned", "Actual", "Diff", "Status", "Tags"],
                tasks.Select(t =>
                {
                    var actual = actuals.GetValueOrDefault(t.Id);
                    return new[]
                    {
                        running?.Task.Id == t.Id ? ">" : "",
                        t.Name,
                        t.Planned is { } p ? Duration.FormatHm(p) : "-",
                        Duration.FormatHm(actual),
                        t.Planned is { } pl ? Signed(actual - pl) : "",
                        t.State.ToString().ToLowerInvariant(),
                        tagsByTask.TryGetValue(t.Id, out var tags) ? string.Join(' ', tags.Select(g => "#" + g.Name)) : "",
                    };
                }),
                rightAligned: [2, 3, 4]);
        }));

        var nameArg = new Argument<string>("name") { Description = "Task name." };
        var plannedOpt = new Option<string?>("--planned", "-p") { Description = "Planned time, e.g. 2h30m, 90m, 1.5." };
        var descriptionOpt = new Option<string?>("--description", "-d") { Description = "Description." };
        var addPhaseOpt = PhaseOption();
        var addTagsOpt = new Option<string[]>("--tag", "-t") { Description = "Tag the task (repeatable), e.g. -t client-x.", AllowMultipleArgumentsPerToken = true };
        var add = new Command("add", "Add a task (to the default phase unless --phase is given).")
        {
            nameArg, plannedOpt, descriptionOpt, addPhaseOpt, addTagsOpt,
        };
        add.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(addPhaseOpt));
            var planned = r.GetValue(plannedOpt) is { } p ? Duration.Parse(p) : (TimeSpan?)null;
            var task = app.Tasks.Add(phase.Id, r.GetRequiredValue(nameArg), planned, r.GetValue(descriptionOpt));
            if (r.GetValue(addTagsOpt) is { Length: > 0 } newTags)
            {
                app.Tags.SetTags(task.Id, newTags);
            }

            Console.WriteLine($"Added '{task.Name}' to phase '{phase.Name}'{(planned is { } pl ? $" (planned {Duration.FormatHm(pl)})" : "")}.");
        }));

        var doneName = new Argument<string>("task") { Description = "Task name (or a unique part of it)." };
        var donePhase = PhaseOption();
        var done = new Command("done", "Mark a task as done.") { doneName, donePhase };
        done.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(donePhase));
            var task = app.Tasks.Resolve(phase.Id, r.GetRequiredValue(doneName));
            app.Tasks.Update(task with { State = TaskState.Done });
            Console.WriteLine($"Marked '{task.Name}' as done.");
        }));

        cmd.Add(list);
        var linkName = new Argument<string>("task") { Description = "Task name (or a unique part of it)." };
        var linkValue = new Argument<string?>("link")
        {
            Description = "Note name for the log book, e.g. \"Project Alpha\" (written as [[Project Alpha]]). Omit to remove it.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var linkPhase = PhaseOption();
        var link = new Command("link", "Set the journal link of a task: the log book's Markdown shows [[link]] instead of the task name.")
        {
            linkName, linkValue, linkPhase,
        };
        link.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(linkPhase));
            var task = app.Tasks.Resolve(phase.Id, r.GetRequiredValue(linkName));
            var updated = app.Tasks.Update(task with { JournalLink = r.GetValue(linkValue) });
            Console.WriteLine(updated.JournalLink is { } l
                ? $"'{updated.Name}' appears as [[{l}]] in the log book."
                : $"'{updated.Name}' appears by its name in the log book.");
        }));

        var tagsTask = new Argument<string>("task") { Description = "Task name (or a unique part of it)." };
        var tagsList = new Argument<string[]>("tags")
        {
            Description = "The tags the task should have, e.g. client-x steuer. Omit to remove all tags.",
            Arity = ArgumentArity.ZeroOrMore,
        };
        var tagsPhase = PhaseOption();
        var tagsCmd = new Command("tags", "Set the tags of a task (replaces its current tags).") { tagsTask, tagsList, tagsPhase };
        tagsCmd.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(tagsPhase));
            var task = app.Tasks.Resolve(phase.Id, r.GetRequiredValue(tagsTask));
            var set = app.Tags.SetTags(task.Id, r.GetValue(tagsList) ?? []);
            Console.WriteLine(set.Count == 0
                ? $"'{task.Name}' has no tags."
                : $"'{task.Name}': {string.Join(' ', set.Select(g => "#" + g.Name))}");
        }));

        cmd.Add(add);
        cmd.Add(done);
        cmd.Add(link);
        cmd.Add(tagsCmd);
        return cmd;
    }

    // ---- tag -----------------------------------------------------------------------------

    private static Command TagCommand()
    {
        var cmd = new Command("tag", "Manage tags and see the time per tag over several weeks.");

        var list = new Command("list", "List all tags with their tasks and tracked time.");
        list.SetAction(Run((app, _) =>
            Table.Print(
                ["Tag", "Tasks", "Tracked", "State"],
                app.Tags.Summaries().Select(x => new[]
                {
                    x.Tag.Name, x.TaskCount.ToString(CultureInfo.InvariantCulture), Duration.FormatHm(x.Tracked),
                    x.Tag.Archived ? "archived" : "",
                }),
                rightAligned: [1, 2])));

        var oldName = new Argument<string>("old") { Description = "Current name." };
        var newName = new Argument<string>("new") { Description = "New name." };
        var rename = new Command("rename", "Rename a tag for all its tasks.") { oldName, newName };
        rename.SetAction(Run((app, r) =>
        {
            var tag = app.Tags.Rename(FindTag(app, r.GetRequiredValue(oldName)).Id, r.GetRequiredValue(newName));
            Console.WriteLine($"Renamed tag to '{tag.Name}'.");
        }));

        var source = new Argument<string>("source") { Description = "Tag to merge away." };
        var target = new Argument<string>("target") { Description = "Tag that takes over its tasks." };
        var merge = new Command("merge", "Merge a tag into another one; the source tag is removed.") { source, target };
        merge.SetAction(Run((app, r) =>
        {
            var into = app.Tags.Merge(FindTag(app, r.GetRequiredValue(source)).Id, FindTag(app, r.GetRequiredValue(target)).Id);
            Console.WriteLine($"Merged into '{into.Name}'.");
        }));

        var archiveName = new Argument<string>("name") { Description = "Tag name." };
        var archive = new Command("archive", "Stop offering a tag; it stays on its tasks and in the statistics.") { archiveName };
        archive.SetAction(Run((app, r) =>
            Console.WriteLine($"Archived '{app.Tags.SetArchived(FindTag(app, r.GetRequiredValue(archiveName)).Id, true).Name}'.")));

        var restoreName = new Argument<string>("name") { Description = "Tag name." };
        var restore = new Command("restore", "Offer an archived tag again.") { restoreName };
        restore.SetAction(Run((app, r) =>
            Console.WriteLine($"Restored '{app.Tags.SetArchived(FindTag(app, r.GetRequiredValue(restoreName)).Id, false).Name}'.")));

        var deleteName = new Argument<string>("name") { Description = "Tag name." };
        var delete = new Command("delete", "Delete a tag; its tasks and their time stay.") { deleteName };
        delete.SetAction(Run((app, r) =>
        {
            var tag = FindTag(app, r.GetRequiredValue(deleteName));
            app.Tags.Delete(tag.Id);
            Console.WriteLine($"Deleted tag '{tag.Name}'.");
        }));

        var statsTags = new Argument<string[]>("tags") { Description = "Tags to show (default: all).", Arity = ArgumentArity.ZeroOrMore };
        var weeksOpt = new Option<int>("--weeks", "-w") { Description = "Number of weeks, the current one included.", DefaultValueFactory = _ => 8 };
        var statsFormat = new Option<string>("--format", "-f") { Description = "Output format.", DefaultValueFactory = _ => "table" };
        statsFormat.AcceptOnlyFromAmong("table", "csv", "json");
        var statsOut = new Option<FileInfo?>("--output", "-o") { Description = "Write to a file instead of the console." };
        var stats = new Command("stats", "Time per tag and week. A task with several tags counts for each of them.")
        {
            statsTags, weeksOpt, statsFormat, statsOut,
        };
        stats.SetAction(Run((app, r) =>
        {
            var names = r.GetValue(statsTags) ?? [];
            var tags = names.Length == 0
                ? app.Tags.List().ToList()
                : names.Select(n => FindTag(app, n)).ToList();
            if (r.GetValue(statsFormat) is "csv" or "json")
            {
                var format = r.GetValue(statsFormat) == "json" ? ExportFormat.Json : ExportFormat.Csv;
                Output(app.Export.TagStats(tags.Select(t => t.Id).ToList(), r.GetValue(weeksOpt), format), r.GetValue(statsOut));
                return;
            }

            var report = app.Tags.Weekly(tags.Select(t => t.Id).ToList(), r.GetValue(weeksOpt));
            Table.Print(
                new[] { "Week of" }.Concat(report.Series.Select(x => x.Tag.Name)).Append("No tag").Append("Total").ToArray(),
                report.Weeks.Select((week, i) => new List<string> { week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                    .Concat(report.Series.Select(x => Duration.FormatHm(x.PerWeek[i])))
                    .Append(Duration.FormatHm(report.Untagged[i]))
                    .Append(Duration.FormatHm(report.Total[i]))
                    .ToArray()),
                rightAligned: Enumerable.Range(1, report.Series.Count + 2).ToArray());
        }));

        cmd.Add(list);
        cmd.Add(rename);
        cmd.Add(merge);
        cmd.Add(archive);
        cmd.Add(restore);
        cmd.Add(delete);
        cmd.Add(stats);
        return cmd;
    }

    private static Tag FindTag(UnruhApp app, string name)
        => app.Tags.Find(name) ?? throw new UnruhException($"Tag '{name.TrimStart('#')}' does not exist. See 'unruh tag list'.");

    // ---- import / export / report ------------------------------------------------------

    private static Command ImportCommand()
    {
        var fileArg = new Argument<FileInfo>("file") { Description = "JSON or CSV file with tasks." };
        var phaseOpt = PhaseOption("Target phase (overrides the phase in the file; must exist).");
        var dryRunOpt = new Option<bool>("--dry-run") { Description = "Only show what would change." };
        var defaultOpt = new Option<bool>("--default") { Description = "Make the target phase the default phase." };
        var closePreviousOpt = new Option<bool>("--close-previous")
        {
            Description = "Close the phase that was the default before (with --default or \"default\": true in the file).",
        };
        var cmd = new Command("import", "Create or update tasks from a JSON or CSV file.")
        {
            fileArg, phaseOpt, defaultOpt, closePreviousOpt, dryRunOpt,
        };
        cmd.SetAction(Run((app, r) =>
        {
            var file = ImportReader.ReadFile(r.GetRequiredValue(fileArg).FullName);
            var dryRun = r.GetValue(dryRunOpt);
            var options = new ImportOptions(r.GetValue(phaseOpt), r.GetValue(defaultOpt) ? true : null, r.GetValue(closePreviousOpt));
            var plan = dryRun ? app.Import.Preview(file, options) : app.Import.Run(file, options);

            if (plan.CreatesPhase)
            {
                Console.WriteLine($"{(dryRun ? "Would create" : "Created")} phase '{plan.PhaseName}'.");
            }

            if (plan.MakesDefault)
            {
                Console.WriteLine($"{(dryRun ? "Would make" : "Made")} '{plan.PhaseName}' the default phase.");
            }

            if (plan.ClosesPhase is { } closed)
            {
                Console.WriteLine($"{(dryRun ? "Would close" : "Closed")} phase '{closed}'.");
            }

            foreach (var c in plan.Changes.Where(c => c.Action != ImportAction.Unchanged))
            {
                var planned = c.Task.Planned is { } p ? $" ({Duration.FormatHm(p)})" : "";
                Console.WriteLine($"  {(c.Action == ImportAction.Create ? "+" : "~")} {c.Task.Name}{planned}");
            }

            Console.WriteLine(
                $"{(dryRun ? "Dry run — nothing changed. " : "")}Phase '{plan.PhaseName}': " +
                $"{plan.Count(ImportAction.Create)} new, {plan.Count(ImportAction.Update)} updated, " +
                $"{plan.Count(ImportAction.Unchanged)} unchanged.");
        }));
        return cmd;
    }

    private static Command ExportCommand()
    {
        var phaseOpt = PhaseOption();
        var formatOpt = FormatOption();
        var slicesOpt = new Option<bool>("--slices", "--entries") { Description = "Export time slices instead of tasks." };
        var outOpt = new Option<FileInfo?>("--output", "-o") { Description = "Write to a file instead of the console." };
        var cmd = new Command("export", "Export tasks (planned/actual) or time slices of a phase.")
        {
            phaseOpt, formatOpt, slicesOpt, outOpt,
        };
        cmd.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(phaseOpt));
            var format = r.GetValue(formatOpt) == "json" ? ExportFormat.Json : ExportFormat.Csv;
            var text = r.GetValue(slicesOpt)
                ? app.Export.Slices(phase.Id, format)
                : app.Export.Tasks(phase.Id, format);
            Output(text, r.GetValue(outOpt));
        }));
        return cmd;
    }

    private static Command ReportCommand()
    {
        var phaseOpt = PhaseOption();
        var formatOpt = new Option<string>("--format", "-f")
        {
            Description = "Output format.",
            DefaultValueFactory = _ => "table",
        };
        formatOpt.AcceptOnlyFromAmong("table", "csv", "json");
        var cmd = new Command("report", "Planned vs. actual time per task of a phase.") { phaseOpt, formatOpt };
        cmd.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(phaseOpt));
            switch (r.GetValue(formatOpt))
            {
                case "csv":
                    Console.Write(app.Export.Tasks(phase.Id, ExportFormat.Csv));
                    return;
                case "json":
                    Console.Write(app.Export.Tasks(phase.Id, ExportFormat.Json));
                    return;
            }

            var report = app.Reports.ForPhase(phase.Id);
            Console.WriteLine($"Report: {phase.Name}");
            var rows = report.Rows.Select(row => new[]
            {
                row.Task.Name,
                row.Planned is { } p ? Duration.FormatHm(p) : "-",
                Duration.FormatHm(row.Actual),
                row.Difference is { } d ? Signed(d) : "",
                row.Percent is { } pct ? $"{pct:0}%" : "",
                row.Task.State.ToString().ToLowerInvariant(),
            }).ToList();
            rows.Add(
            [
                "Total",
                Duration.FormatHm(report.TotalPlanned),
                Duration.FormatHm(report.TotalActual),
                Signed(report.TotalDifference),
                report.TotalPercent is { } tp ? $"{tp:0}%" : "",
                "",
            ]);
            Table.Print(["Task", "Planned", "Actual", "Diff", "%", "Status"], rows, rightAligned: [1, 2, 3, 4], separatorBeforeLast: true);
        }));
        return cmd;
    }

    // ---- config --------------------------------------------------------------------------

    /// <summary>Known settings: key, description, default, validation/normalisation.</summary>
    private static readonly (string Key, string Description, string Default, Func<string, string> Normalize)[] KnownSettings =
    [
        (SettingKeys.PickerHotkey, "Global hotkey for the task picker", Hotkey.Default.ToString(), v => Hotkey.Parse(v).ToString()),
        (AbsenceSettings.EnabledKey, "Detect absences while a task runs (true/false)", "true", ParseBool),
        (AbsenceSettings.ThresholdKey, "Minutes without input that count as absence (1-240)", "5",
            v => AbsenceSettings.ParseThreshold(v).TotalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
    ];

    private static string ParseBool(string value) => value.Trim().ToLowerInvariant() switch
    {
        "true" or "yes" or "on" or "1" => "true",
        "false" or "no" or "off" or "0" => "false",
        _ => throw new UnruhException($"'{value}' is not a valid value. Use true or false."),
    };

    private static Command ConfigCommand()
    {
        var cmd = new Command("config", "Show or change settings (the desktop app picks up changes within a few seconds).");

        var list = new Command("list", "List all settings.");
        list.SetAction(Run((app, _) =>
        {
            Table.Print(
                ["Key", "Value", "Default", "Description"],
                KnownSettings.Select(k => new[] { k.Key, app.Settings.Get(k.Key) ?? k.Default, k.Default, k.Description }));
        }));

        var getKey = new Argument<string>("key") { Description = "Setting name, e.g. hotkey.picker." };
        var get = new Command("get", "Show one setting.") { getKey };
        get.SetAction(Run((app, r) =>
        {
            var known = FindSetting(r.GetRequiredValue(getKey));
            Console.WriteLine(app.Settings.Get(known.Key) ?? known.Default);
        }));

        var setKey = new Argument<string>("key") { Description = "Setting name, e.g. hotkey.picker." };
        var setValue = new Argument<string>("value") { Description = "New value, e.g. Ctrl+Alt+T." };
        var set = new Command("set", "Change a setting.") { setKey, setValue };
        set.SetAction(Run((app, r) =>
        {
            var known = FindSetting(r.GetRequiredValue(setKey));
            var value = known.Normalize(r.GetRequiredValue(setValue));
            app.Settings.Set(known.Key, value);
            Console.WriteLine($"{known.Key} = {value}");
        }));

        var unsetKey = new Argument<string>("key") { Description = "Setting name." };
        var unset = new Command("unset", "Reset a setting to its default.") { unsetKey };
        unset.SetAction(Run((app, r) =>
        {
            var known = FindSetting(r.GetRequiredValue(unsetKey));
            app.Settings.Set(known.Key, null);
            Console.WriteLine($"{known.Key} = {known.Default} (default)");
        }));

        cmd.Add(list);
        cmd.Add(get);
        cmd.Add(set);
        cmd.Add(unset);
        return cmd;
    }

    private static (string Key, string Description, string Default, Func<string, string> Normalize) FindSetting(string key)
        => KnownSettings.FirstOrDefault(k => string.Equals(k.Key, key.Trim(), StringComparison.OrdinalIgnoreCase)) is { Key: not null } found
            ? found
            : throw new UnruhException($"Unknown setting '{key}'. Known: {string.Join(", ", KnownSettings.Select(k => k.Key))}.");

    // ---- start / stop / status -----------------------------------------------------------

    private static Command StartCommand()
    {
        var taskArg = new Argument<string>("task") { Description = "Task name (or a unique part of it)." };
        var phaseOpt = PhaseOption();
        var atOpt = AtOption("Start time for a retroactive switch, e.g. 10:30 or -15m (the running slice is cut there).");
        var createOpt = new Option<bool>("--create", "-c") { Description = "Create the task if it does not exist." };
        var cmd = new Command("start", "Start tracking a task (stops the running one).") { taskArg, phaseOpt, atOpt, createOpt };
        cmd.SetAction(Run((app, r) =>
        {
            var phase = app.Phases.Resolve(r.GetValue(phaseOpt));
            var name = r.GetRequiredValue(taskArg);
            TaskItem task;
            try
            {
                task = app.Tasks.Resolve(phase.Id, name);
            }
            catch (UnruhException) when (r.GetValue(createOpt))
            {
                task = app.Tasks.Add(phase.Id, name);
                Console.WriteLine($"Created task '{task.Name}' in phase '{phase.Name}'.");
            }

            var at = ParseAt(app, r.GetValue(atOpt));
            var slice = app.Tracking.Start(task.Id, at);
            Console.WriteLine($"Tracking '{task.Name}' since {LocalTime(app, slice.Start)}.");
        }));
        return cmd;
    }

    private static Command StopCommand()
    {
        var atOpt = AtOption("Stop time, e.g. 17:45.");
        var cmd = new Command("stop", "Stop tracking.") { atOpt };
        cmd.SetAction(Run((app, r) =>
        {
            var running = app.Tracking.GetRunning();
            var stopped = app.Tracking.Stop(ParseAt(app, r.GetValue(atOpt)));
            if (stopped is null || running is null)
            {
                Console.WriteLine("Nothing is running.");
                return;
            }

            Console.WriteLine(
                $"Stopped '{running.Task.Name}' at {LocalTime(app, stopped.End!.Value)} " +
                $"({Duration.FormatHm(stopped.End.Value - stopped.Start)}).");
        }));
        return cmd;
    }

    private static Command StatusCommand()
    {
        var cmd = new Command("status", "Show what is being tracked.");
        cmd.SetAction(Run((app, _) =>
        {
            var running = app.Tracking.GetRunning();
            if (running is null)
            {
                Console.WriteLine("Not tracking.");
                return;
            }

            var elapsed = app.Clock.GetUtcNow() - running.Slice.Start;
            Console.WriteLine(
                $"Tracking '{running.Task.Name}' ({running.Phase.Name}) since {LocalTime(app, running.Slice.Start)} — {Duration.FormatHm(elapsed)}.");
        }));
        return cmd;
    }

    // ---- log book ------------------------------------------------------------------------

    private static Command LogCommand()
    {
        var cmd = new Command("log", "Log book: write down what you did per task and copy a day as Markdown for your journal.");

        var textArg = new Argument<string>("text") { Description = "What you did." };
        var taskOpt = new Option<string?>("--task", "-t") { Description = "Task name or a unique part of it (default: the running task)." };
        var phaseOpt = PhaseOption();
        var atOpt = AtOption("Time of the entry, e.g. 10:30, -15m or \"2027-01-05 16:00\" (default: now).");
        var add = new Command("add", "Add a log entry for the running task (or --task).") { textArg, taskOpt, phaseOpt, atOpt };
        add.SetAction(Run((app, r) =>
        {
            var text = r.GetRequiredValue(textArg);
            var at = ParseAt(app, r.GetValue(atOpt));
            if (r.GetValue(taskOpt) is { } name)
            {
                var phase = app.Phases.Resolve(r.GetValue(phaseOpt));
                var task = app.Tasks.Resolve(phase.Id, name);
                app.Log.Add(task.Id, text, at);
                Console.WriteLine($"Logged for '{task.Name}'.");
            }
            else if (at is not null)
            {
                var running = app.Tracking.GetRunning() ?? throw new UnruhException("Nothing is being tracked. Use --task to choose the task.");
                app.Log.Add(running.Task.Id, text, at);
                Console.WriteLine($"Logged for '{running.Task.Name}'.");
            }
            else
            {
                if (app.Tracking.GetRunning() is null)
                {
                    throw new UnruhException("Nothing is being tracked. Use --task to choose the task.");
                }

                var info = app.Log.AddToRunning(text);
                Console.WriteLine($"Logged for '{info.Task.Name}'.");
            }
        }));

        var showDate = DateOption();
        var show = new Command("show", "List the log entries of a day.") { showDate };
        show.SetAction(Run((app, r) =>
        {
            var day = ParseDay(app, r.GetValue(showDate));
            var entries = app.Log.OnDay(day);
            if (entries.Count == 0)
            {
                Console.WriteLine($"No log entries on {day:yyyy-MM-dd}.");
                return;
            }

            var zone = app.Clock.LocalTimeZone;
            string SliceText(long? sliceId)
            {
                if (sliceId is not { } id)
                {
                    return "-";
                }

                var slice = app.Slices.Get(id).Slice;
                var end = slice.End is { } en ? TimeZoneInfo.ConvertTime(en, zone).ToString("HH:mm") : "now";
                return $"{TimeZoneInfo.ConvertTime(slice.Start, zone):HH:mm}-{end}";
            }

            Table.Print(
                ["Id", "Slice", "Task", "Entry"],
                entries.Select(e => new[]
                {
                    e.Entry.Id.ToString(CultureInfo.InvariantCulture),
                    SliceText(e.Entry.SliceId),
                    e.Task.Name,
                    e.Entry.Text,
                }),
                rightAligned: [0]);
        }));

        var mdDate = DateOption();
        var outOpt = new Option<FileInfo?>("--output", "-o") { Description = "Write to a file instead of the console." };
        var md = new Command("md", "Print a day's log entries as Markdown bullets, grouped by task.") { mdDate, outOpt };
        md.SetAction(Run((app, r) =>
        {
            var day = ParseDay(app, r.GetValue(mdDate));
            Output(app.Log.Markdown(day), r.GetValue(outOpt));
        }));

        var idArg = new Argument<long>("id") { Description = "Id of the entry (see 'unruh log show')." };
        var delete = new Command("delete", "Delete a log entry.") { idArg };
        delete.SetAction(Run((app, r) =>
        {
            var info = app.Log.Get(r.GetRequiredValue(idArg));
            app.Log.Delete([info.Entry.Id]);
            Console.WriteLine($"Deleted \"{info.Entry.Text}\" ({info.Task.Name}).");
        }));

        cmd.Add(add);
        cmd.Add(show);
        cmd.Add(md);
        cmd.Add(delete);
        return cmd;
    }

    private static Option<string?> DateOption()
        => new("--date", "-d") { Description = "Day: yyyy-MM-dd, today, yesterday or -N days (default: today)." };

    private static DateOnly ParseDay(UnruhApp app, string? text)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(app.Clock.GetUtcNow(), app.Clock.LocalTimeZone).Date);
        var t = text?.Trim().ToLowerInvariant();
        return t switch
        {
            null or "" or "today" => today,
            "yesterday" => today.AddDays(-1),
            _ when t.StartsWith('-') && int.TryParse(t[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var days) => today.AddDays(-days),
            _ when DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
            _ => throw new UnruhException($"'{text}' is not a valid day. Use yyyy-MM-dd, today, yesterday or -N."),
        };
    }

    // ---- helpers -------------------------------------------------------------------------

    private static Option<string?> PhaseOption(string description = "Phase name (default: the default phase).")
        => new("--phase") { Description = description };

    private static Option<string?> AtOption(string description) => new("--at") { Description = description };

    private static Option<string> FormatOption()
    {
        var opt = new Option<string>("--format", "-f")
        {
            Description = "Output format.",
            DefaultValueFactory = _ => "csv",
        };
        opt.AcceptOnlyFromAmong("csv", "json");
        return opt;
    }

    private static Func<ParseResult, int> Run(Action<UnruhApp, ParseResult> action) => result =>
    {
        try
        {
            var app = new UnruhApp(result.GetValue(DbOption));
            action(app, result);
            return 0;
        }
        catch (UnruhException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    };

    /// <summary>"10:30" (today, local time), "2027-01-05 10:30" or "-15m".</summary>
    private static DateTimeOffset? ParseAt(UnruhApp app, string? text)
        => string.IsNullOrWhiteSpace(text)
            ? null
            : TimeInput.Parse(text, app.Clock.GetUtcNow(), app.Clock.LocalTimeZone);

    private static string LocalTime(UnruhApp app, DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, app.Clock.LocalTimeZone);
        var today = TimeZoneInfo.ConvertTime(app.Clock.GetUtcNow(), app.Clock.LocalTimeZone).Date;
        return local.Date == today ? local.ToString("HH:mm") : local.ToString("yyyy-MM-dd HH:mm");
    }

    private static string Signed(TimeSpan value) => value > TimeSpan.Zero ? "+" + Duration.FormatHm(value) : Duration.FormatHm(value);

    private static void Output(string text, FileInfo? file)
    {
        if (file is null)
        {
            Console.Write(text);
            return;
        }

        File.WriteAllText(file.FullName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Console.WriteLine($"Wrote {file.FullName}");
    }
}
