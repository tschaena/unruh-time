# Unruh Time

A small personal time tracker for Windows: plan tasks in named phases, track
time against them, and compare planned with actual time.

![Demo: create a task that started 15 minutes ago, then look at the journal and the report](docs/demo.gif)

[See more features in a longer demo](docs/features.gif) (GIF, 2 minutes)

- **Fast switching**: a global hotkey (`Ctrl+Alt+G`) opens a small box to find
  or create a task and start it. A mini window always shows what is running.
- **Fix it afterwards**: split, reassign and merge time slices, or start a task
  retroactively when you forgot to switch.
- **Absence detection**: asks what to do with the time you were away.
- **Reports** by phase, day and tag; a log book that copies your day as
  Markdown (for Obsidian, for example).
- **Command line** (`unruh`), with import and export as JSON and CSV.

Your data stays on your computer, in one SQLite file. The app has no account,
no cloud and no telemetry.

## Project status

I wrote this for my own use and share it in case it is useful to others. There
is **no support and no promised maintenance**: I may change things, or stop, at
any time. You are welcome to fork it and make it your own.

There are **no releases or installers**, on purpose. Build it yourself, as
described below.

Versions are only Git tags such as `v0.1.0`, for a state that worked for me; below
1.0 anything can change. A newer version may upgrade the database, and older
versions cannot open it after that, so copy the file before you update. I use the
issues as my own to-do list.

## Build

You need 64-bit Windows and the .NET 10 SDK:

```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
```

Then, in a new terminal in the folder of this repository:

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

This creates the folder `publish` with `UnruhTime.exe` (desktop app) and
`unruh.exe` (command line). Copy the whole folder anywhere, for example to
`%LOCALAPPDATA%\Programs\UnruhTime`, and start `UnruhTime.exe`. Exit the app
before you publish into the folder it runs from.

To run it on a machine without the SDK, install the .NET 10 Desktop Runtime
there, or build with `-SelfContained`. The options are described in
[publish.ps1](publish.ps1).

## First steps

1. `Ctrl+Alt+G`, type a name, `Enter`: creates the task and starts it. Add `~2h`
   for an estimate, or `@10:30` or `@-15m` to start it retroactively.
2. Closing the main window keeps the app running in the tray; exit it from the
   tray menu.
3. If another program uses the hotkey (Google Drive does), choose another one in
   the settings (`Ctrl+,`). "Start with Windows" is there too.

From the command line (`.\publish\unruh.exe`, or `unruh` if its folder is in your `PATH`):

```powershell
unruh import examples/tasks.json --dry-run   # shows what would change
unruh start "api auth"
unruh status
unruh stop
unruh report
```

`unruh --help` lists all commands. [SPEC.md](SPEC.md) describes every feature,
shortcut and file format in detail.

The database is `%LOCALAPPDATA%\UnruhTime\unruh.db`. Use another file with the
settings, `--db <path>` or the environment variable `UNRUH_DB`.

## Development

```powershell
dotnet build
dotnet test
dotnet run --project src/UnruhTime.App -- --db test.db
dotnet run --project src/UnruhTime.Cli -- --db test.db status
```

`UnruhTime.Core` contains the logic and the database, `UnruhTime.App` (WPF) and
`UnruhTime.Cli` are built on it. The tests cover the core.

## Credits

The way of working is inspired by Grindstone. Unruh Time is not affiliated with
or endorsed by its makers. *Unruh* is German for the balance wheel of a watch.

Much of the code was written with Claude (Anthropic).

## License

[MIT](LICENSE)
