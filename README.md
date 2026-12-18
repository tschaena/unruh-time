# Unruh Time

A small personal time tracker for Windows: plan tasks in named phases, track
time against them, and compare planned vs. actual time.

See [SPEC.md](SPEC.md) for the full specification and milestones.

## Status

- [x] M1 — Core, SQLite database, command line (`unruh`)
- [x] M2 — Main window
- [x] M3 — Mini window, tray, task picker (`Ctrl+Alt+G`)
- [ ] M4 — Time slices view, split / reassign slices, move / merge tasks
- [ ] M5 — Absence detection
- [ ] M6 — Report view, settings, single-file build

## Build and test

Requires the .NET 10 SDK.

```powershell
dotnet build
dotnet test
```

## Desktop app

```powershell
dotnet run --project src/UnruhTime.App
```

Main window: double-click or `Enter` starts/stops a task, `Ctrl+N` new task,
`F2` edit, `Del` delete, `Ctrl+F` search. The app refreshes every few seconds,
so changes made with the CLI show up automatically. Only one instance runs;
starting it again brings the window to the front. `--db <path>` works here too.

Closing the main window keeps Unruh Time running in the tray (exit from the
tray menu). `Ctrl+Alt+G` opens the task picker from anywhere: type to find a
task and press `Enter`, or type a new name to create and start it.
`~2h` sets an estimate, `@10:30` or `@-15m` switches retroactively.

If `Ctrl+Alt+G` is taken by another program (Google Drive uses it), pick
another one via tray menu → "Change hotkey…" or:

```powershell
unruh config set hotkey.picker "Ctrl+Alt+T"
```

## Command line

```powershell
# create tasks for a phase from a file (JSON or CSV, see examples/)
unruh import examples/tasks.json --dry-run
unruh import examples/tasks.json
unruh phase default "Sprint 2027-01"

# track
unruh start "api auth"
unruh start settings --at 10:30     # forgot to switch at 10:30
unruh task add "Hotfix" --planned 45m
unruh start hotfix --create
unruh stop
unruh status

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
