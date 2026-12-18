# Unruh Time

A small personal time tracker for Windows: plan tasks in named phases, track
time against them, and compare planned vs. actual time.

See [SPEC.md](SPEC.md) for the full specification and milestones.

## Status

- [x] M1 — Core, SQLite database, command line (`unruh`)
- [ ] M2 — Main window
- [ ] M3 — Mini window, tray, task picker (`Ctrl+Alt+G`)
- [ ] M4 — Day view, split / reassign entries, move / merge tasks
- [ ] M5 — Absence detection
- [ ] M6 — Report view, settings, single-file build

## Build and test

Requires the .NET 10 SDK.

```powershell
dotnet build
dotnet test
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
unruh export --entries --format json
```

Run `unruh --help` or `unruh <command> --help` for all options. The database
lives in `%LOCALAPPDATA%\UnruhTime\unruh.db`; use `--db <path>` or the
`UNRUH_DB` environment variable for another file.

During development, run the CLI with
`dotnet run --project src/UnruhTime.Cli -- <args>`.
