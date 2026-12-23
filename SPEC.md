# Unruh Time — Specification

A small, personal time-tracking app for Windows. Tasks are planned in named
**planning phases**, time is tracked against them, and a report compares planned
vs. actual time per task.

Status: **draft v1**, for review before implementation.

---

## 1. Goals and non-goals

**Goals**
- Plan tasks with an estimated time in a named planning phase.
- Track time with one click; always see what is running (mini window).
- Switch to or create a task very quickly (global hotkey `Ctrl+Alt+G`, like Grindstone).
- Fix mistakes afterwards, especially "forgot to switch task" (split / reassign time).
- Detect absence and ask what to do with the away time.
- Report planned vs. actual per task and phase.
- Bulk-create tasks and export data from the command line (JSON / CSV).
- Ships as a Windows build (framework-dependent, or self-contained on request), data stored in SQLite.

**Non-goals (v1)**
- Categories, tags, projects, sub-tasks — tasks are a flat list per phase.
- Multi-user, sync, cloud, billing/rates, invoices.
- Start/end dates on phases.

---

## 2. Concepts

### Phase (planning phase)
- Has a **name** (unique) and a status: `active` or `closed`.
- Exactly **one phase is the default**. Newly created tasks (GUI quick-add,
  main window, CLI import without `--phase`) go into the default phase.
- The default phase can be changed at any time (GUI and CLI).
- Closing a phase hides it from the task pickers; its report stays available.
  A closed phase cannot be the default.
- Deleting a phase removes its tasks and time slices too (after a confirmation
  that says how many tasks and how much tracked time). The default phase
  cannot be deleted; deleting the phase of the running task stops tracking.

### Task
- Belongs to exactly one phase.
- Fields: `name`, `description` (optional), `planned` (duration, optional),
  `status` (`open` / `done` / `archived`), sort order, `journal link`
  (optional note name, see 3.10).
- Task names are unique within a phase, done and archived tasks included:
  typing the name of a done/archived task (picker, `start --create`, "New task")
  reopens it instead of creating a second one. Other phases may reuse a name.
- Actual time = sum of its time slices.
- Optionally has **tags** (see below).

### Tag
- An optional, free label on tasks, across phases: `#client-x`, `#steuer`. A task
  has any number of tags; most tasks have none. A tag is one word (no spaces or
  commas), unique case-insensitively, created the first time it is used.
- Tags are entities, not text: **renaming** a tag changes it for all its tasks,
  **merging** moves the tasks of one tag to another (duplicates collapse),
  **archiving** stops offering it but keeps it on its tasks and in statistics,
  **deleting** takes it off its tasks (tasks and time stay). Merging two tasks
  unites their tags.
- Statistics: time per tag and local calendar week (Monday to Sunday), the last N
  weeks, empty weeks as 0, a slice crossing a week boundary split there, a running
  slice counted up to now. A task with several tags counts fully for each tag, so
  tags can add up to more than the total; the total ("All") and the time on tasks
  without a tag ("No tag") are shown separately.
- GUI: *Report* tab, "By tag" (`Ctrl+4`; "By phase" is the planned-vs-actual report): tag list (tick to chart, `F2` rename/merge, context
  menu rename/merge into…/archive/delete), grouped bars of hours per week, a table of the same
  figures, and the tasks of the ticked tags grouped by phase (time in the shown weeks and in total, subtotal per phase). Tags are set in the task dialog, shown in the task list (and found by its search). CLI: `unruh tag list|rename|merge|archive|restore|delete|stats`,
  `unruh task tags <task> <tags…>`, `unruh task add -t <tag>`.

### Time slice
- A block of tracked time (as in Grindstone): one start/stop of a task.
  A task accumulates many slices; its actual time is their sum.
- Belongs to one task. Fields: `start`, `end` (null = running), `note` (optional).
- **At most one slice is running** at any time. Starting a task stops the
  running one at the same instant.
- Slices never overlap (enforced on edit; an overlapping edit is rejected
  with a clear message).
- **Resume instead of sliver**: starting a task whose slice ended just before
  (no other slice in between, gap ≤ the resume gap, default 30 s, setting
  0–600 s, 0 = off) continues that slice; the gap counts as worked.
- **Join on task change**: a slice that moves to another task (reassign, edit,
  split) is merged with the neighbouring slices of that task within the same
  resume gap (as in *Merge time slices*, 3.5). The two parts of a split are
  never merged with each other.
- Times are stored in UTC, displayed in local time.

### Log entry
- One line of what was done ("Reviewed PR 42"), written for a task.
  Belongs to one task and optionally to one of its time slices (the slice it
  was done in); fields: `slice`, `at` (gives the day and the order; not shown),
  `text` (single line, not empty).
- Follows its task when tasks are merged; deleted with its task. Follows its
  slice when the slice is reassigned or split (entries after the split time go
  with the second part); keeps living without a slice when the slice is deleted.

---

## 3. Features

### 3.1 Main window
- Phase selector (defaults to the default phase) and a "set as default" action.
  Phase menu (`⋯`): rename, close (archive) / reopen, delete, "Show closed phases"
  (off by default, remembered). Closed phases stay selectable in the Report tab.
- "New task" with a name the phase already has: offers to use the existing task,
  or to reopen it if it is done or archived (its tracked time is kept).
- One toolbar above the list: phase selector, `⋯` phase menu (new, set as
  default, rename, close, reopen, delete, import, show closed phases), search,
  "Show done", time slices panel toggle, "New task".
- Task list: two columns. **Task**: name, with a "done" / "archived" badge
  (such tasks are faded). **Time**: "actual / planned" (just actual without a
  plan), the overrun in red ("+0:12") and a thin progress bar below (red above
  100 %); the tooltip gives actual, planned and difference.
- Tabs: **Tasks** (`Ctrl+1`), **Journal** (`Ctrl+2` / `Ctrl+D`), **Report**
  (`Ctrl+3` / `Ctrl+R`); no separate windows. The log book lives in the Journal
  tab (`Ctrl+L` focuses its input line).
- Right of the task list: the **time slices panel** of the selected task,
  opened and closed with the clock button in the toolbar or `Ctrl+T`, width set by
  dragging the splitter; open state and width are remembered. Settings: gear button or
  `Ctrl+,`.
- Running task is highlighted; elapsed time updates live.
- Seconds only where time runs: the elapsed time of the running slice (header,
  mini window) is `h:mm:ss`; everything else is `h:mm` / `HH:mm` (a duration
  under half a minute shows as `<0:01`). Dialogs that edit times (slice, split)
  keep seconds.
- Colours follow the Fluent theme (light / dark): success colour for running,
  critical colour for over plan and errors.
- Design basics (App.xaml): font sizes only from the Fluent type ramp
  (caption 12, body 14, body large 18, subtitle 20, title 28; icons 10 / 12 /
  14); spacing on a 4 px grid (4, 8, 12, 16, 24); secondary text (hints,
  details, placeholders) uses the theme's secondary text colour, not opacity.
- Start/stop by double-click, `Enter` or the small play / stop button at the
  start of the row; context menu for task actions (3.5).
- Filter: show / hide done tasks. Search box.

### 3.2 Mini window
- Small, borderless, **always on top**, draggable; position is remembered.
- Width: drag the left or right edge. Zoom: `Ctrl`+mouse wheel or the
  context menu (larger / smaller / reset size). The edges nearest to the
  screen border stay in place. Width and zoom are remembered.
- Always fully visible: after moving, resizing, at start and when monitors
  change (undocking, resolution, taskbar), the window is moved into the
  working area of the nearest monitor. Such automatic moves are not saved,
  so the remembered position applies again when the monitor is back at the
  next start.
- Shows: running task name, elapsed time for the current slice, today's
  total for that task.
- Buttons: stop (or "resume last task" when idle) and switch / new task
  (opens the task picker, 3.3).
- Double-click opens the main window. Context menu, in groups: switch task,
  edit task (the running or else the last one, e.g. to rename it; same dialog
  as in the main window, which stays closed); quick log entry, log entry for
  another task or time; open, journal; window size (larger / smaller / reset),
  hide.
- Shown/hidden via the tray menu and a button in the main window; the
  choice is remembered. Default position: bottom right above the taskbar.

### 3.3 Task picker (switch or create)
- Global hotkey **`Ctrl+Alt+G`** (same as Grindstone; configurable) opens one
  small input box, centred on screen, focused.
- Typing filters the open tasks of active phases (fuzzy match on name;
  ties: default phase first, then most recently tracked). With empty input
  the most recently tracked tasks are listed. `↑`/`↓` select, `Enter`
  starts the selected task, a mouse click does the same.
- If the typed text matches no task exactly, the list shows an item
  **"Create 'xyz'"**; `Enter` on it creates the task in the default phase
  **and starts it**. `Shift+Enter` = create without starting. "Create" is the
  first item when only weak (fuzzy) matches exist, otherwise the last.
- Optional suffixes in the input:
  - `~2h30m` estimate for a new task (also `~1.5h`, `~90m`).
  - `@10:30` **switch retroactively**: the running slice is cut at 10:30 and
    the chosen/new task starts at 10:30. This is the fast path for
    "I forgot to switch". `@-15m` = 15 minutes ago.
  - The line below the list shows how the input is understood
    ("Starts at 10:30 — the running task is stopped at that time") or errors.
- `Esc` or clicking elsewhere closes the box without changes.
- The hotkey is configurable: tray menu "Change hotkey…" (press the new
  combination) or `unruh config set hotkey.picker Ctrl+Alt+T`; a running app
  picks up CLI changes within a few seconds. Allowed: Ctrl/Alt/Win (+Shift)
  with A–Z, 0–9, F1–F24, Space, Insert, Delete, Home, End, PageUp/Down,
  Pause or an arrow key.
- If another program already uses the hotkey (e.g. Google Drive takes
  `Ctrl+Alt+G`), a tray message says so; the picker stays available from the
  tray menu and the mini window.
- The same picker is used by the mini window ("switch") and the tray menu.

### 3.4 Time slices view
- **Per task** (time slices panel beside the task list): all slices of the
  selected task (newest first by default), as cards with date, start, end,
  duration and note; the panel follows the selection in the task list
  (context menu "Show time slices", `Ctrl+T`).
- **Per day** (Journal tab): a timeline bar of the day (one colour per task,
  hour scale, "now" marker; click a block to select its slice) and the
  slices of the day as cards, with gaps (untracked time ≥ 1 min) between
  them and the day's tracked / untracked totals. Opened with `Ctrl+D`, from
  the tray menu or the mini window's context menu; `Alt+←/→` changes the
  day.
- In both views a sort button switches between oldest and newest first
  (remembered per tab; the Journal tab starts oldest first); gaps stay between
  their slices.
- In both views: add, edit (task / date / start / end / note), delete, split
  reassign and merge slices (3.5); multi-select for reassigning, merging or
  deleting several at once. Double-click or `Enter` edits a slice; on a gap it adds a slice
  that fills the gap. Wherever a task is chosen, typing a new name creates
  it in the default phase.
- Notes on slices are shown in exports.

### 3.5 Editing, splitting, moving, merging
- **Edit task**: rename, change planned time, description, status.
- **Edit time slice**: change start / end / note, delete.
- **Split time slice** (the "forgot to switch" fix): pick a slice, drag a
  slider (or type the time, to the second) to where you actually switched;
  a bar shows both parts with their durations. Each part gets a task
  (existing or newly created); the part before keeps the original task by
  default. Splitting at several points is possible by repeating.
- **Reassign time slice**: move one or more slices to another task.
- **Merge time slices**: two or more slices of one task with no slice of
  another task between them become one slice (earliest start to latest end;
  the gaps count as worked, asks first if they add up to ≥ 1 min). Notes are
  joined, log entries move to the merged slice; merging the running slice
  keeps it running.
- **Add manual slice**: add a time slice for a task with start/end
  (rejected if it overlaps).
- **Move task**: to another phase (with all its slices).
- **Merge tasks**: merge task A into task B → A's slices move to B,
  planned times are added, A is deleted.
- **Delete task**: only with confirmation; deletes its slices.

### 3.6 Absence detection
- Uses Windows idle time (no keyboard/mouse input) plus lock / sleep / resume
  events.
- Threshold configurable (default **5 minutes**). Only active while a task
  is running.
- When the user returns, a dialog shows: "You were away from 10:12 to 10:47
  (35 min)" with the options:
  1. **Keep** — the time counts for the running task.
  2. **Discard** — the running slice is cut at the start of the absence;
     tracking resumes now (checkbox "resume tracking", default on).
  3. **Assign to another task** — the away period becomes a slice of a
     chosen / new task (e.g. "Meeting"); tracking of the original task
     resumes now.
- Default answer: Discard. If the user doesn't answer, the timer keeps
  running unchanged; the dialog stays until answered (closing it = keep).
  Further absences wait until the open dialog is answered.
- A locked screen (also switching users) counts as absent for its whole
  duration once it reaches the threshold, even if the mouse is moved on the
  lock screen; idle time right before locking is included. Shorter locks are
  ignored.
- Sleep and hibernate count as no input; a sleep period is also detected
  when the PC is woken with a key press.
- If the app was not running while a timer was running (closed, crashed),
  the next start shows the same dialog for the period since the last
  heartbeat (written every minute while the user is active).
- No absence is reported if the task was stopped or switched meanwhile.
- Settings: `unruh config set absence.thresholdMinutes 10`,
  `absence.enabled false`; tray menu "Detect absence" toggles it.

### 3.7 Report
- Report tab, per phase (opens on the phase of the Tasks tab): figures for
  planned, actual and difference, "% of plan", how many tasks are over plan;
  table with task, planned, actual, difference, %, a bar "actual vs.
  planned" (red beyond the plan, mark = planned) and status; sortable.
- Unplanned tasks (no estimate) are listed with actual only.
- Durations shown as `h:mm` or decimal hours (checkbox, remembered).
- Export from the report view to CSV / JSON (same format as the CLI):
  tasks or time slices.
- **By day** (Report tab, "By day"): figures for tracked time, number of
  tasks and phases, first start and last end; table of the tasks worked on
  with phase, time on that day, share of the day, all-time total (red beyond
  the plan), planned and status. Only the part of a slice inside the day
  counts. Opens on the day of the Journal tab.
- Day navigation (Journal tab and day report): previous / next day
  (`Alt+←/→`), "Today", and a click on the date for a calendar (pick a day or type the
  date and press `Enter`).

### 3.8 Import of a plan (clipboard, file)
- For handing over a plan from another tool, e.g. the planning sheet at the
  end of a weekly planning: copy a task list (JSON or CSV, 4.1) and import it
  in a few steps.
- Opened with `Ctrl+Shift+V` in the main window, "Import tasks…" in the phase
  menu (`⋯`) or the tray menu (reads the clipboard), or by dropping a `.json`
  / `.csv` file on the main window. In the dialog: "Paste" (`Ctrl+V`), "Open
  file…", or drop a file or text on it.
- Preview before anything changes: target phase (new / existing / default),
  the tasks marked new (+), updated (~, with the planned time before → after)
  or unchanged (=), and the counts. Errors (invalid JSON, no task list in the
  clipboard, closed phase as default) are shown in the dialog.
- "Make it the default phase": checked if the file says `"default": true`,
  the phase is new, or it already is the default (then fixed).
- "Close the previous default phase 'X'": only when the phase becomes the
  default; the choice is remembered.
- Import runs in one transaction (same rules as `unruh import`); afterwards
  the Tasks tab shows the imported phase.

### 3.9 Tray icon and settings
- Tray icon shows running/stopped state; tooltip = running task and time.
- Menu: show main window, task picker, stop, day view, show/hide mini
  window, import tasks, change hotkey, detect absence, exit.
- Left click on the tray icon opens the main window.
- Closing the main window hides it to the tray (a one-time balloon explains
  this); the app ends only via "Exit". `--minimized` starts without the main
  window (for autostart).
- Settings dialog (gear button, `Ctrl+,`, tray "Settings…"): start with
  Windows (HKCU Run entry, starts `--minimized`), report in decimal hours,
  picker hotkey, absence detection and threshold, database file.
- The database location is stored in `%LOCALAPPDATA%\UnruhTime\config.json`
  (read by the app and the CLI; `--db` and `UNRUH_DB` take precedence);
  changing it offers a restart. Existing data is not moved.
- Theme follows Windows light/dark setting.

### 3.10 Log book (daily journal)
- During the day, write short entries of what you did. They go to the running
  task unless another task is chosen; entries for earlier days or other times
  are possible.
- A new entry goes into the running slice of its task; the time of day is
  not shown anywhere, only the slice (or "no slice").
- Ways to write one: **mini window ✎ button**: a single text field opens
  right below the button, focused; `Enter` adds the entry to the running
  task's slice (if nothing runs: to the last task, no slice), `Esc` closes.
  Log input line of the **Journal** tab (`Ctrl+L` focuses it, `Enter` adds; if a
  slice is selected, its task is chosen and the entry goes into that slice;
  the placeholder says where it goes). "Log entry…" dialog (tray menu, mini
  window menu, context menu of a slice or a task): task, day and the slice of
  that task on that day, or no slice. Task picker with a leading `+`
  (`+ fixed the build` logs for the running task), `unruh log add`.
- The Journal tab shows each entry as a bullet in the card of its slice (also in
  the time slices panel of a task); entries without a slice appear in a card
  per task after the slices. Double-click edits, right-click deletes. The day
  as Markdown: copy button (`Ctrl+Shift+C`; tray: "Copy today's log as
  Markdown") and an optional preview panel beside the slices:

  ```
  - Settings page
  	- Sketched layout
  - [[Projects/Alpha]]
  	- Reviewed PR 42
  ```

  Every task with tracked time on that day appears, also without entries
  (then as a bullet without sub-bullets), as does every task with entries;
  in the order the tasks were first worked on or logged (a slice over
  midnight counts for both days). Entries are indented with a tab
  (Obsidian's default). A task with a
  journal link (task dialog, `unruh task link`) is written as `[[link]]`, so
  it links to that note; `Note|Alias` works too. Otherwise the task name is
  used.

---

## 4. Command line (`unruh`)

The CLI works on the same database and can run while the GUI is open.

```
unruh phase list
unruh phase create <name> [--default]
unruh phase default <name>
unruh phase close <name>
unruh phase reopen <name>
unruh phase rename <old> <new>
unruh phase delete <name> [--yes]   # --yes needed if it has tasks

unruh import <file.json|file.csv> [--phase <name>] [--default] [--close-previous] [--dry-run]
unruh export [--phase <name>] [--format json|csv] [--slices] [-o <file>]
unruh report [--phase <name>] [--format table|json|csv]

unruh task list [--phase <name>]
unruh task add <name> [--planned 2h30m] [--description <text>] [--phase <name>]
unruh task done <task> [--phase <name>]
unruh start <task> [--phase <name>] [--at 10:30] [--create]
unruh stop [--at 17:45]
unruh status

unruh task link <task> [<link>] [--phase <name>]   # no link = remove it
unruh log add <text> [--task <task>] [--phase <name>] [--at 10:30]
unruh log show [--date yyyy-MM-dd|today|yesterday|-N]
unruh log md [--date ...] [-o <file>]
unruh log delete <id>

unruh config list | get <key> | set <key> <value> | unset <key>

global option: --db <path>   (or environment variable UNRUH_DB)
```

- `--phase` omitted → default phase.
- `<task>` may be the exact name or a unique part of it (case-insensitive).
- `--at` accepts `HH:mm` (today), `yyyy-MM-dd HH:mm` or `-15m`; `start --at`
  is the retroactive switch.
- `config` settings: `hotkey.picker` (default `Ctrl+Alt+G`),
  `absence.enabled` (default `true`), `absence.thresholdMinutes`
  (default `5`).
- Exit code ≠ 0 and a readable message on errors.
- `import` is idempotent per task name: an existing task with the same name in
  the target phase is updated (planned, description), not duplicated.
  `--dry-run` shows what would change. `--default` (or `"default": true` in
  the JSON) makes the target phase the default phase; `--close-previous` then
  closes the phase that was the default before. A closed phase cannot become
  the default (reopen it first).

### 4.1 Import formats

JSON (the `phase` block is optional; if given, the phase is created if missing
and used as target unless `--phase` overrides it; `"default": true`, also
allowed as `"phase": { "name": "…", "default": true }`, makes it the default
phase):

```json
{
  "phase": "Sprint 2027-01",
  "default": true,
  "tasks": [
    { "name": "API auth", "planned": "6h", "description": "OAuth login" },
    { "name": "Settings page", "planned": "2h30m" }
  ]
}
```

CSV (UTF-8, header required, `,` or `;` detected automatically):

```csv
name,planned,description
API auth,6h,OAuth login
Settings page,2.5,
```

An optional `tags` column (CSV: separated by spaces, e.g. `#steuer client-x`) or
`"tags": ["steuer", "client-x"]` (JSON) **adds** tags to the task; existing tags
are never removed by an import.

`planned` accepts `6h`, `2h30m`, `90m`, `1:30` or a plain decimal number
(= hours).

### 4.2 Export formats
- `export` (tasks): `phase, name, description, planned_hours, actual_hours,
  difference_hours, status, tags` (CSV: tags separated by spaces; JSON: an array).
- `export --slices` (alias `--entries`): one row per time slice: `phase, task, start, end,
  duration_hours, note` (ISO 8601 local time with offset).
- JSON uses the same field names.

---

## 5. Technical design

- **Stack**: C# / .NET 10 (LTS), WPF (Fluent theme, `ThemeMode=System`),
  SQLite via Microsoft.Data.Sqlite with plain SQL (no ORM), CLI parsing with
  System.CommandLine.
- **Solution layout**
  ```
  src/UnruhTime.Core    domain, persistence, import/export, report, time-slice ops
  src/UnruhTime.App     WPF app (main window, mini window, tray, hotkeys, idle)
  src/UnruhTime.Cli     console app, executable name "unruh"
  tests/UnruhTime.Tests unit tests for Core
  ```
- **Database**: `%LOCALAPPDATA%\UnruhTime\unruh.db` (configurable: `--db`,
  `UNRUH_DB`, or `config.json` from the settings), WAL mode,
  schema migrations on startup (`PRAGMA user_version`). A new database starts
  with one phase named "Default". Concurrent use by GUI and CLI; the GUI
  refreshes when the DB changes (file watcher / polling).
- **Single instance** GUI (second start brings the existing window forward).
- **Build**: `publish.ps1` runs `dotnet publish` for win-x64, by default
  framework-dependent with ReadyToRun → a ~4 MB folder with `UnruhTime.exe`
  (window title "Unruh Time") and `unruh.exe`; needs the .NET 10 Desktop
  Runtime. Fastest start (measured: first start after a build ~1–4 s instead
  of 5–23 s self-contained; later starts ~1 s either way). `-SelfContained`
  builds single files instead (`UnruhTime.exe` ~170 MB, `unruh.exe` ~75 MB),
  no .NET needed on the target machine; `-Compress` halves their size but
  makes the app use ~130 MB more memory while running.
  Icon: `src/UnruhTime.App/Assets/UnruhTime.ico` (the balance wheel).
  Installer (optional, later).

### 5.1 Schema (draft)

```
phase       (id, name UNIQUE NOCASE, is_default, status, created_utc)
task        (id, phase_id → phase, name NOCASE, description, planned_minutes NULL,
             status, sort_order, created_utc;  UNIQUE(phase_id, name))
time_entry  (id, task_id → task, start_utc, end_utc NULL, note)
            times in Unix seconds; partial unique index = max. one running slice
log_entry   (id, task_id → task, at_utc, text, slice_id → time_entry)  -- v2; slice_id v3; task.journal_link v2
setting     (key, value)
```

---

## 6. Milestones

| # | Content | Done when |
|---|---------|-----------|
| M1 | Core, DB, CLI (phases, import/export, report, start/stop) + tests | Import a JSON, start/stop via CLI, report shows numbers |
| M2 | Main window: phase selector, task list, live timer, edit task | Tracking works from the GUI |
| M3 | Mini window, tray, task picker (`Ctrl+Alt+G`), retroactive switch | Daily use possible without the main window |
| M4 | Time slices view (per task and per day), edit/split/reassign slices, move/merge tasks | "Forgot to switch" can be fixed in < 30 s |
| M5 | Absence detection, sleep/crash handling | Away time is asked for |
| M6 | Report view, settings, single-file build | `UnruhTime.exe` runs on a clean machine |

---

## 7. Open points

- Icon (idea: stylised balance wheel).
- ~~Should done tasks still be startable?~~ Yes: starting a done task reopens it.
