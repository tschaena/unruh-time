# Unruh Time

A small personal time tracker for Windows: plan tasks in named phases, track
time against them, and compare planned vs. actual time.

See [SPEC.md](SPEC.md) for the full specification and milestones.

## Status

- [x] M1 — Core, SQLite database, command line (`unruh`)
- [x] M2 — Main window
- [x] M3 — Mini window, tray, task picker (`Ctrl+Alt+G`)
- [x] M4 — Time slices view, split / reassign slices, move / merge tasks
- [x] M5 — Absence detection
- [x] M6 — Report view, settings, single-file build

## Build and test

Requires the .NET 10 SDK. Install it with winget (it includes the runtimes):

```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
```

Then, in a new terminal:

```powershell
dotnet build
dotnet test
```

## Release build

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

(Windows blocks unsigned scripts by default, so `.\publish.ps1` alone fails;
`-ExecutionPolicy Bypass` allows it for this one call. Options go after the
file name, e.g. `... -File .\publish.ps1 -SelfContained`.) This
creates `publish\UnruhTime.exe` (desktop app) and `publish\unruh.exe`
(command line) with their DLLs, about 4 MB, for 64-bit Windows. They are
precompiled (ReadyToRun) and use the installed **.NET 10 Desktop Runtime**
(Windows offers the download if it is missing); this starts fastest. On a
machine without the SDK, install the runtime with winget:

```powershell
winget install --id Microsoft.DotNet.DesktopRuntime.10 -e
```

Copy the whole folder anywhere (e.g. `%LOCALAPPDATA%\Programs\UnruhTime`) and
turn on "Start with Windows" in the settings. Exit the app before publishing
into the folder it runs from.

`-SelfContained` builds two single files instead (about 170 + 80 MB) that run
without any .NET installation; the first start after a build or a reboot is
much slower. Add `-Compress` to make them about half as big, at the cost of
noticeably more memory while running. Use an empty output folder when
switching between the two kinds.

## Desktop app

```powershell
dotnet run --project src/UnruhTime.App
```

Main window: tabs Tasks, Journal and Report (`Ctrl+1`…`Ctrl+3`). Beside the
task list a resizable panel shows the time slices of the selected task
(clock button in the toolbar or `Ctrl+T`). The list shows per task the time
as "actual / planned" with a thin progress bar (red when over plan).
Double-click or `Enter` starts/stops a task, `Ctrl+N` new task, `F2` edit,
`Del` delete, `Ctrl+F` search, `Ctrl+,` settings (autostart, hotkey, absence
detection, database file). The Report tab also shows the time per task of a single day or
per tag, and compares planned and actual time
per task of a phase and exports tasks or time slices as CSV/JSON. Finished phases
can be closed (archived) or deleted from the phase menu `⋯` next to the phase selector. The app refreshes every few seconds,
so changes made with the CLI show up automatically. Only one instance runs;
starting it again brings the window to the front. `--db <path>` works here too.

Closing the main window keeps Unruh Time running in the tray (exit from the
tray menu). `Ctrl+Alt+G` opens the task picker from anywhere: type to find a
task and press `Enter`, or type a new name to create and start it.
`~2h` sets an estimate, `@10:30` or `@-15m` switches retroactively.

Fixing time afterwards: open the **Journal** tab (`Ctrl+D`, tray or mini
window) or the **Time slices** panel beside the task list (`Ctrl+T`). There you can edit,
add, delete, **split** (forgot to switch: drag the slider to the real switch
time and give one part to another task) and **reassign** slices; "Fill…" on
a gap adds a slice for it. Tasks can be moved to another phase or merged into
another task from the task list's context menu.

Absence detection: after 5 minutes without keyboard or mouse input, a locked
screen or sleep while a task runs, Unruh Time asks on your return
whether to keep the time, discard it or assign it to another task (e.g. a
meeting). Change it with `unruh config set absence.thresholdMinutes 10` or
switch it off in the tray menu ("Detect absence").

Import a plan: copy a task list (JSON or CSV, see `examples/`), e.g. at the
end of a weekly planning, and press `Ctrl+Shift+V` in the main window (or
tray menu → "Import tasks…", or drop the file on the main window). A preview
shows the phase and which tasks are new, updated or unchanged; it can make
the phase the default and close the previous default phase.

Log book for your daily journal: write down what you did during the day.
An entry belongs to the time slice in which you did it (if any), and the
**Journal** tab shows it right in that slice's card. Fastest way: the ✎ button of
the mini window opens a single text field right below it, `Enter` adds the
entry to the running task's slice. Or use the log line of the Journal tab
(`Ctrl+L`, `Enter` adds; select a slice first to log into it), the tray
menu ("Log entry…"), `+ what I did` in the task picker, or "Add log entry…"
in the context menu of a slice or a task. "Copy Markdown" in the Journal tab
(`Ctrl+Shift+C`, or tray → "Copy today's log as Markdown") copies the day
as bullets grouped by task, ready to paste into Obsidian: every task you
tracked time on or logged that day, with its entries as sub-bullets. Give a task a
**journal link** in its edit dialog (e.g. `Projects/Alpha`) to have it
written as `[[Projects/Alpha]]` instead of its name.

If `Ctrl+Alt+G` is taken by another program (Google Drive uses it), pick
another one via tray menu → "Change hotkey…" or:

```powershell
unruh config set hotkey.picker "Ctrl+Alt+T"
```

## Command line

```powershell
# create tasks for a phase from a file (JSON or CSV, see examples/)
unruh import examples/tasks.json --dry-run
unruh import examples/tasks.json --default        # also: --close-previous

# track
unruh start "api auth"
unruh start settings --at 10:30     # forgot to switch at 10:30
unruh task add "Hotfix" --planned 45m
unruh start hotfix --create
unruh stop
unruh status

# log book
unruh log add "Reviewed PR 42"                    # for the running task
unruh log add "Sketched layout" --task settings --at 9:00
unruh log md                                      # today as Markdown; --date yesterday
unruh task link "api auth" "Projects/Alpha"       # shown as [[Projects/Alpha]]

# evaluate
unruh report
unruh export --format csv -o tasks.csv
unruh export --slices --format json
```

Run `unruh --help` or `unruh <command> --help` for all options. The database
lives in `%LOCALAPPDATA%\UnruhTime\unruh.db`; use `--db <path>` or the
`UNRUH_DB` environment variable for another file.

During development, run the CLI with
`dotnet run --project src/UnruhTime.Cli -- <args>`.
