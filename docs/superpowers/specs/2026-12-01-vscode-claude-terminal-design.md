# Start Claude in VS Code's terminal

## Intent
When a desktop shortcut or `cr code` opens VS Code for a profile, a terminal inside that window is already running
Claude under that profile, with no typing.

## Goals
- `cr code [name] [dir] --claude` opens VS Code as today and also makes Claude start in the window's integrated terminal.
- The shortcut dialog shows a **Start Claude in VS Code's terminal** checkbox only when **VS Code** is chosen. It is ticked by default. Shortcuts made with it pass `--claude` through:
  - the `.lnk` gets `--launch code <profile> <dir> --claude`;
  - the tray runs `clauderoo code <profile> <dir> --claude`.
- Shortcuts made with 0.5.0 (no flag) keep working exactly as they do now.
- Opening the same folder any other way (File › Open, the recent list, a plain `code .`) starts nothing.

## Non-goals
- No clauderoo VS Code extension.
- No Cursor or `--editor` support for the flag beyond what falls out for free: the same `.vscode/tasks.json` works in Cursor, so it isn't blocked, but it isn't tested either.
- No `.gitignore` changes. The user decides whether `.vscode/tasks.json` is committed.
- No way to switch off VS Code's "allow automatic tasks" prompt. A workspace can't, by design.

## Anti-goals
- Claude starting by surprise in a window clauderoo didn't open for that purpose.
- Losing anything in a user's existing `tasks.json`: other tasks, comments or formatting.

## Approaches
- **A. A task that follows the window's profile (picked).** One fixed task runs `cr code-session`. That command starts Claude only when the window was opened by `cr code --claude`, and uses that window's profile.
- B. A task with the profile written into it (`cr run work`). Claude would start on every open, and the file would flip between profiles.
- C. Plain `claude` in the task. It would start under the default profile on a normal open and skip Claude-token injection.

The user picked A.

## Design (calls made by Claude; open to correction)
- **Marker.** `cr code --claude` adds `CLAUDEROO_START_CLAUDE=1` to the editor's environment, next to the `CLAUDEROO_PROFILE` it already sets. Only `--claude` sets it, so a window that inherits `CLAUDEROO_PROFILE` some other way (e.g. `code .` typed in a clauderoo terminal) doesn't start Claude.
- **`cr code-session`** (new, hidden from the main help list, kept in completion):
  - If `CLAUDEROO_START_CLAUDE` isn't `1` or `CLAUDEROO_PROFILE` is missing, it prints `Not opened by clauderoo with --claude; nothing to start.` and exits 0.
  - Otherwise it behaves exactly like `clauderoo run <CLAUDEROO_PROFILE> <current folder>` in place. That includes token injection, and it sets the profile's variables explicitly, so leftovers from VS Code's first start don't matter in this terminal.
  - An unknown profile gives `run`'s usual error.
- **The task**, written to `<dir>/.vscode/tasks.json` by `cr code --claude` on every launch (idempotent):
  - label `Claude (clauderoo)`, `type: "process"`, `command: "cr"`, `args: ["code-session"]`;
  - `runOptions: { runOn: "folderOpen" }`, `presentation: { reveal: "always", focus: true, panel: "dedicated" }`, `problemMatcher: []`.
- **Merging into `tasks.json`:**
  - No file or no `.vscode` folder: create them with `"version": "2.0.0"` and the one task.
  - A task labelled `Claude (clauderoo)` already exists: leave the file alone.
  - Plain JSON without comments: add the task to `tasks` and write the file back atomically (`AtomicFile`), keeping the other content.
  - The file has comments, or doesn't parse: don't touch it. `cr code` prints one line naming the file and the task to add by hand, and VS Code still opens.
- **Order.** The task is written before VS Code is launched, so the folder-open trigger sees it on first open.
- **Already open.** If the folder is already open in VS Code, the window is only focused and the task doesn't run again. This matches the README caveat, which gets one more sentence.
- **First run.** VS Code asks "This folder has tasks that run automatically…". `cr code --claude` prints a one-line heads-up the first time it creates the task for a folder.

## Left to the builder
- How the JSON merge is implemented (System.Text.Json nodes, plus a comment check before parsing).
- Tests:
  - `code-session` with and without the marker;
  - the merge cases (none, existing task, other tasks, comments, broken JSON);
  - `cr code --claude` writing the file and setting the marker;
  - `--launch code … --claude` passing through, and old 4-argument shortcuts still parsing;
  - the dialog checkbox showing only for VS Code and being written into the shortcut.
- README (`code` row and the VS Code caveat) and a CHANGELOG `[Unreleased]` entry.
