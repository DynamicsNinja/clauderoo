# How it works

Where clauderoo keeps its files, how shared items reach each profile, and what it promises never to do.

[← Back to README](../README.md)

**Contents:** [Layout](#layout) · [Sharing model](#sharing-model) · [Safety guarantees](#safety-guarantees) · [Settings file](#settings-file) · [Log file](#log-file)

## Layout

```
%USERPROFILE%\.claude                      ← home profile (read-only to clauderoo)
%USERPROFILE%\.clauderoo\
├── config.json                            ← profiles, providers, env vars, default
├── logs\clauderoo.log                     ← warnings, errors and key actions
└── profiles\
    ├── work\                              ← CLAUDE_CONFIG_DIR for "work"
    │   ├── plugins  ──junction──► ~/.claude/plugins
    │   ├── skills   ──junction──► ~/.claude/skills
    │   ├── settings.json   (copied from home + provider overlay)
    │   └── .claude.json    (own login; mcpServers merged from home)
    └── _removed\                          ← removed profiles end up here
```

Each profile is a `CLAUDE_CONFIG_DIR`. Starting a session sets that variable and the profile's environment variables, then runs `claude`. The default profile is set in your user environment, so new terminals pick it up.

## Sharing model

The home profile is the source of truth. Other profiles follow it in one direction only, from home to the profile:

- **Folders** (`plugins`, `skills`, `hooks`, `agents`, `commands`, `output-styles`) are junctions that point at the home folders.
- **Files** (`settings.json`, `CLAUDE.md`, `keybindings.json`) are copied.
- **MCP servers** (`mcpServers` in `~/.claude.json`) are merged into the profile's `.claude.json`.

If you edit a copied file inside a profile, the next sync replaces it with home's version and keeps a `.bak-<timestamp>` copy next to it. To keep a profile's own version, run `cr own <profile> <item>`, for example with `settings.json`, `skills` or `mcpServers`. `cr share <profile> <item>` goes back to following home.

`cr shared add <name>` shares more of home the same way: an added folder is a junction, an added file is copied. Names must be a single file or folder directly inside `~/.claude`; sign-ins (`.credentials.json`), `.claude.json`, `projects`, `history.jsonl`, `sessions`, `todos` and similar per-account data are refused.

The commands are listed under [Commands › Sharing](commands.md#sharing).

### Leaving things out of one profile

`cr exclude <profile> <item>/<entry>` keeps the rest of an item shared and leaves out one entry:

- **MCP servers:** the profile gets home's servers minus the excluded ones.
- **Folders** (`skills`, `agents`, `commands`, `hooks`, `output-styles` and added folders): instead of one junction, the profile's folder becomes a real folder holding a junction for each sub-folder of home's folder and a copy of each file, minus the excluded entries. It follows home on every sync: new entries appear, removed ones go. A `.clauderoo-filtered.json` file in it records what clauderoo put there; clauderoo only ever removes those (links non-recursively), so anything else you put in the folder is left alone. When the last exclusion goes, the folder turns back into one junction, unless it holds files of its own.
- **Plugins:** Claude Code keeps every installed plugin in the shared `plugins` folder (with `installed_plugins.json`, marketplaces and caches that refer to each other by path) and turns each one on or off with `enabledPlugins` in `settings.json`. So the `plugins` folder stays one junction, and an excluded plugin is written as `"enabledPlugins": { "<name>@<marketplace>": false }` into the profile's copy of `settings.json`. `plugins/<name>` covers that name from every marketplace. A profile that owns its `settings.json` can't have plugins excluded this way: turn them off in its own `settings.json`, or run `cr share <profile> settings.json` first. A project's own `.claude/settings.json` can still turn a plugin back on there.

`cr include <profile> <item>/<entry>` shares it again. `cr own` on a filtered folder turns its links into copies, so the owned folder never leads into home.

## Safety guarantees

- clauderoo never writes inside `~/.claude` or `~/.claude.json`.
- From each Claude-login profile's `.credentials.json`, clauderoo reads only the access token, its expiry and the plan (subscription type and rate-limit tier), in memory only, to fetch usage. It never writes, copies, logs or shows the token, and never refreshes it. It never reads the sign-in file of a Vertex, API-key or Claude-token profile.
- Tokens and API keys are never printed or logged, and API keys and Claude tokens are stored only in encrypted form (DPAPI).
- Removed profiles are moved, never deleted, and junctions are unlinked before a move. Only `cr purge` (or **Delete permanently** under **Restore removed profiles…** on the Settings page) deletes a removed copy, after asking, and it never follows a junction.

## Settings file

The CLI, the tray app, the MCP server and `cr auto --once` can all change `config.json` at the same time. Each change takes a machine-wide lock for that file, reads it fresh, applies the change and replaces the file in one move, so no change is lost to another one. Reading never waits: the file is always whole. If another process holds the lock for more than 10 seconds, the change fails with a message asking you to try again.

`config.json` has a `schemaVersion` (currently `1`; a file without one counts as `1`). An older file is upgraded when it's read and saved in the new format on the next change. A file written by a newer clauderoo is still read, with unknown settings kept, but changes are refused until you update clauderoo, so an older version never overwrites settings it doesn't understand.

## Log file

clauderoo keeps a log at `%USERPROFILE%\.clauderoo\logs\clauderoo.log`, written by the CLI, the tray app and the MCP server: warnings, errors, sync problems, auto-switch decisions, default changes and settings saves. It's capped at 1 MB, with two older files kept (`clauderoo.1.log`, `clauderoo.2.log`). Each line says which program wrote it. Tokens, API keys and anything that looks like a secret are removed before a line is written. `cr logs` shows the end of it.
