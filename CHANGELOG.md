# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed
- clauderoo sets itself up: a first install, or the tray app's first start (after a winget install, or `cr tray`), sets it up and opens the main window, so you can add a profile or import one a colleague exported. Setup only writes clauderoo's own settings, so there's nothing to confirm, and you no longer have to find the tray icon and click **Set up clauderoo**. That button stays for the one case that needs you: `CLAUDE_CONFIG_DIR` already set. Reinstalls and upgrades work as before.

## [1.4.0] - 2026-12-04

clauderoo for colleagues who only have Vertex AI at work, and an installer that tells you what it did.

### Added
- **Vertex AI without a Claude subscription:** when a profile becomes Vertex (set up, or imported from a colleague's export) and the home profile isn't signed in to Claude, that profile becomes the default, so the tray's Start and plain `claude` use it. The tray stops listing a home profile nobody signed in to. A default you picked, or a signed-in home, is never changed. See [Only Vertex AI at work](README.md#only-vertex-ai-at-work-no-claude-subscription).

### Fixed
- Setting up clauderoo no longer fails with "Home folder not found" when Claude Code was just installed and hasn't run yet: it creates the empty `~/.claude` folder Claude's first run would.
- `install.cmd` no longer closes its window as soon as it finishes. It ends with what happened and what to do next (set up clauderoo from the tray icon, or run `cr init`), and waits for a key.

## [1.3.0] - 2026-12-04

A first install now sets up everything clauderoo needs: the .NET runtime and Claude Code.

### Added
- **`install.cmd` in the release zip:** double-click it to install. If the .NET 10 Desktop Runtime is missing, it installs it first, with winget or from Microsoft's signed installer, so you no longer have to get it yourself.
- **Install Claude Code from clauderoo:** if Claude Code isn't installed, `install.cmd` asks whether to install it. Starting a profile from the tray app, a desktop shortcut or VS Code also offers to install it, instead of opening a window that only says `claude` is missing. Both use Anthropic's installer, and nothing is installed unless you say yes.

### Fixed
- Starting a profile from the tray app no longer fails with "'claude' was not found on PATH" when Claude Code was installed after the tray app started. The tray app now picks up PATH changes, and clauderoo also looks for `claude` on the current PATH, not only the one it started with.

## [1.2.0] - 2026-12-04

The tray app starts as soon as you install.

### Changed
- `install` now starts the tray app when it finishes. If the tray app is already running, `install` asks it to restart on the new version. Pass `--no-tray` to skip this.

## [1.1.0] - 2026-12-04

Shortcuts you can pin, edit and point at the terminal you want.

### Added
- **Pin to taskbar** in the shortcut dialog: after Create, Windows asks "Pin to taskbar?" and pins that shortcut as its own button. Several shortcuts can be pinned side by side.
- **Edit shortcut…** on the Folders page: change every setting of a shortcut (name, folder, Terminal or VS Code, terminal app, previous conversation, icon). Saving updates the desktop shortcut and its taskbar pin. The Folders list shows which folders have a shortcut, and where.
- **Choose the terminal app per shortcut:** a Terminal shortcut opens the Windows Terminal or console window and the shell (Command Prompt, Windows PowerShell, PowerShell 7) you pick for it; only installed ones are offered. `cr run --tab` takes `--terminal wt|conhost` and `--shell cmd|pwsh|powershell` too.
- A shortcut's icon shows what it opens: a small badge with the real icon of its shell or of VS Code.

### Changed
- New shortcuts are named after what they open: "Terminal · work · app" or "VS Code · work · app".
- On the Auto-switch page, the threshold and the order are greyed out while auto-switch is off.

### Fixed
- Opening a desktop shortcut no longer shows clauderoo as starting on the taskbar or brings its window forward: the shortcut opens a terminal or VS Code, not clauderoo. Edit an older shortcut and save it (Folders page) if it still does.

## [1.0.0] - 2026-12-03

The first stable release: a new look for the whole app.

### Added
- **More icons…** in the Desktop shortcut dialog: a searchable picker of every Fluent icon. The chosen icon becomes the shortcut's picture, in the colour you picked.

### Changed
- **A new look.** Light and dark themes (System, Light, Dark in Settings), a tray flyout on left click, and one window for profiles, folders, conversations, auto-switch and settings.
- **Polish throughout.** One set of Fluent icons, one spacing and type scale, readable contrast in both themes and in high contrast, a visible keyboard focus ring, and one dialog layout with the main action on the right. Destructive confirmations name their action (**Remove**, **Delete**), and Remove can be undone from the result line.
- A new promo video in the README, showing the new windows.
- The README and docs screenshots show the new windows in both themes, on a transparent background with a soft shadow, and include the icon picker and the dark right-click menu.

## [0.9.0] - 2026-12-02

### Added
- **Import from a link.** `cr import https://…` (and **File › Import › From a link…**) downloads a team's shared profile export, shows what it will create and asks first. Keys can go in the link (always masked in output) or in one header (`--header` prompts for it, `--header-env` reads it from an environment variable).

## [0.8.1] - 2026-12-01

### Fixed
- `cr help` no longer sends you to the README for shell completion (that section moved to the docs): the completion script's own first line tells you how to install it.

### Added
- An 80-second promo video at the top of the README. `tools/promo-video` re-renders it: an HTML timeline captured frame by frame with headless Edge, original synthesised music, and ffmpeg.

### Changed
- The README is now a short landing page (video, features, install, quick start with real output, limitations). The full manual moved to `docs/`: commands, providers, features, how it works and troubleshooting.
- A **Sponsor** button (Buy Me a Coffee) on the repository page.

## [0.8.0] - 2026-12-01

### Added
- **Folder launcher.** Press Ctrl+Alt+C anywhere to pick a mapped folder (filter by profile, type to search) and open it in a terminal (Enter) or VS Code (Ctrl+Enter).

## [0.7.0] - 2026-12-01

### Added
- **Resume the previous conversation.** Desktop shortcuts (and `cr start`/`run`/`code --claude` with `--previous`) can resume the last conversation in that folder, or ask first, in a terminal or in VS Code's terminal. Headless runs aren't offered, and a conversation that may still be open in another window is asked about first. Delegated runs (the MCP `delegate` tool) are no longer saved as conversations.

### Changed
- README screenshots show the current app, re-rendered from sample data with the new `tools/Screenshots`; new ones show the Folders tab, the Desktop shortcut dialog and the shortcut icons.

## [0.6.0] - 2026-12-01

### Added
- **Start Claude in VS Code's terminal.** `cr code --claude`, and a new checkbox in the Desktop shortcut dialog, open VS Code with Claude already running in its terminal under the same profile. Claude starts only in the folder the window was opened for, and the shortcut dialog adds the task itself and tells you when it can't.
- **Shortcut icons.** Pick one of 20 pictures in one of 20 colours for a desktop shortcut's icon, so several shortcuts are easy to tell apart.

## [0.5.0] - 2026-12-01

### Added
- **Desktop shortcut…** on the profile manager's Folders tab: an icon that starts Claude as that profile in a chosen folder, in your terminal or in VS Code.

## [0.4.2] - 2026-11-20

### Fixed
- When a profile's sign-in has expired, the profile manager's usage **Refresh** seemed to do nothing: it only checked again and found the same expired sign-in. It now offers **Start session to renew** instead (Claude renews the sign-in when a session starts), and the line under the usage bars shows when the profile was last checked, so a Refresh that finds nothing new still shows it ran.

## [0.4.1] - 2026-11-19

### Added
- The version shows at the bottom of the tray's **Settings** submenu, and in **Tools › About clauderoo** in the profile manager.

### Changed
- When a setup check's list appears, the Vertex model fields fold away so the Account tab doesn't scroll around the list.
- README screenshots show the new profile manager and tray menu.

## [0.4.0] - 2026-11-19

### Changed
- **Profile manager redesigned.** A header shows the profile's name, provider and account, sessions running, its usage bars, and **Start session** / **Set as default**. Below it, tabs: **Account** (provider as a dropdown, Vertex model names folded under *Models (optional)*, the setup check), **Folders (n)** (projects that use the profile, and *Start session opens in*), **Environment (n)** and **Sharing**. **Save** and a new **Revert** sit under the tabs; Folders and Sharing say they save right away. The tabs scroll, so the window has a fixed size and fits small screens.
- The profile manager's list shows each profile's account and its usage (`5h 42% · 7d 63%`). List-wide and app-wide actions moved to a **File** / **Tools** menu bar; only **New**, **Rename** and **Remove** stay under the list.
- Tray menu: rows read `name · account · usage` (the icon shows the provider); a bold **Start ‹default›** comes first; **Update to vX** sits under the header with its own icon; **Advanced** is now **Settings**, with a **Troubleshoot** group; **Refresh usage** shows how old the numbers are; **Continue a conversation** has its own icon.
- Clearer labels: **Restore removed profiles…**, **Connect Claude to clauderoo (MCP)…**, **Auto-switch at 90% usage**, **Include a live test**, **Start session opens in**, **Reset**, **Remove variable**.

### Fixed
- Usage colours now follow one rule in the tray and the profile manager: amber from the auto-switch threshold (or 70%), red from 90%. Before, 78% was amber in the window and plain in the tray.
- A signed-out profile no longer shows stale usage bars in the profile manager, and "not signed in" is said once.
- Providers whose usage isn't tracked (Vertex, API key, Claude token) no longer show an empty Usage box.
- A highlighted tray row with coloured parts (near a limit, not signed in) draws all its text in the highlight colour.

## [0.3.2] - 2026-11-19

### Fixed
- The update window was blank: its text was squeezed to 1 pixel wide.
- **Refresh usage** no longer makes the open tray menu flicker when the new numbers arrive.

## [0.3.1] - 2026-11-19

### Added
- **Check for updates now…** under Advanced in the tray menu checks GitHub right away and offers **Update now** when a newer version exists.

### Changed
- The tray checks for updates every 6 hours instead of once a day, so a new release shows up the same day.
- Tray menu items that change a setting keep the menu open and show the change in place: **Start with Windows**, **Auto-switch**, **Check for updates automatically**, **New sessions open in**, **Refresh usage** (shows *Refreshing usage…*, then the new numbers) and **Set as default** (the star moves). Items that open a window or start a session still close it.

## [0.3.0] - 2026-11-19

### Added
- `cr start` in a folder that isn't mapped offers to map it to the profile being started (yes / no / never for this folder).
- `cr start <name>` in a folder mapped to a different profile asks before starting: start it anyway, start the mapped profile instead (default), or remap the folder.
- `cr start` says it is starting Claude (profile and folder) before Claude's own start-up, instead of a silent terminal.
- The tray's **Update to vX** downloads and installs in a progress window instead of a terminal, then restarts the tray on the new version.

### Changed
- `cr upgrade` restarts a running tray app itself instead of asking you to (a tray older than this release still needs restarting by hand once).

## [0.2.0] - 2026-11-18

### Added
- `cr removed` lists removed copies of profiles with when they were removed and their size (`--json` too).
- `cr restore <name> --at <id>` restores a specific removed copy instead of the newest. A restore now also brings back the profile's isolated folder.
- `cr purge [name] [--at <id>] [--older-than <age>] [--all] [--yes]` permanently deletes removed copies, after showing what goes and the space freed. It removes junctions as links and never touches their targets.
- **Removed…** in the profile manager window lists removed copies, with **Restore** and **Delete permanently**.
- `cr startdir <name> [<dir> | --clear]` sets the folder **Start session** opens a profile in; `cr list` (and `--json`) shows it, and the profile manager has a **Start folder** field with **Browse…**.
- `cr clone <source> <new>` (also `cr add <new> --from <source>` and **Duplicate…** in the profile manager) copies a profile's provider, Vertex settings, environment variables, owned items and start folder. Never the sign-in, conversations or API key/token.
- `cr home [<path>]` shows the home Claude folder, or points clauderoo at it after `~/.claude` moved, re-linking every profile.
- `config.json` has a `schemaVersion`, with step-by-step upgrades of older files. A file from a newer clauderoo is still read, but changes are refused instead of overwriting settings this version doesn't understand.
- A log file at `~/.clauderoo/logs/clauderoo.log` (1 MB, three files) for warnings, errors, sync problems, auto-switch decisions and settings saves, from the CLI, the tray app and the MCP server. Secrets are never written to it.
- `cr logs [--path] [--tail N]` shows the end of the log, or where it is.
- `cr exclude <profile> <item>/<entry>` and `cr include` leave single entries of a shared item out of one profile: a skill, agent, command, hook or output style, an MCP server (`mcpServers/<name>`) or a plugin (`plugins/<name>[@marketplace]`). `cr exclude <profile>` and `cr list` show what each profile leaves out, and exports carry it.
- `cr shared list`, `cr shared add <name> [--dir|--file]` and `cr shared remove <name>` share more files and folders of the home profile. Sign-ins, `.claude.json`, conversations, history and sessions can't be added, and the built-in items can't be removed.
- The profile manager has a **Sharing…** window per profile: each shared item's state (shared, own copy, or what's left out), with **Own**, **Share again** and **Choose what's shared…**.
- `cr config terminal wt|conhost` and `cr config shell cmd|pwsh|powershell` choose where `--tab` and the tray open sessions and which shell runs them. The `terminal` setting is now honoured (`conhost` forces a console window). With PowerShell, prompts and folders may contain `" % ! ;`. Also in the tray under **Advanced › New sessions open in**.
- `cr wt-profiles [--remove]` adds a "Claude · <name>" Windows Terminal profile for each profile, kept up to date as profiles change.
- `cr code [name] [dir]` opens VS Code (or Cursor with `--cursor`, or `--editor <exe>`) with the profile's environment, so the Claude Code extension uses that profile. The tray has **Open in VS Code…** for each profile.
- `cr check <name> --live` tests an API key (one free call to the Anthropic models list) or a Claude token (one tiny `claude -p` prompt, since a setup token can only make model requests). clauderoo now records when each key and token was saved, and `cr status`, `cr check`, the tray's Problems list and the manager warn when a Claude token nears or passes its one-year life (`tokenWarnAfterDays` in `config.json`, default 335).
- `cr doctor [--json]` and the tray's **Advanced › Check this PC…**: a read-only, parallel checklist of Claude Code and its version, Windows Terminal, gcloud (with Vertex profiles), the install folder and `PATH`, the MCP server registration, the home folder, the default profile and every profile's shared-folder links.
- `cr completion powershell|bash` prints a tab-completion script for commands, flags and profile names.
- MCP tools `which_profile`, `list_sessions` and `check_profile` (all read-only).
- `cr env <name> --json`.
- `cr auto --schedule on|off [--every N]` creates or removes a per-user Task Scheduler task that runs `auto --once` without a console window. `cr auto --schedule` on its own says whether the task is set up.
- `cr uninstall --purge` also deletes `~/.clauderoo` after you confirm, removing junctions as links only and never touching `~/.claude`.
- The manager's **Export…** can export only the selected profile.
- Switching a profile away from an API key or Claude token keeps the saved secret, so switching back reuses it: `cr provider <name> apikey|token` takes an empty answer (or `--keep`) to use it and `--new` to replace it, and the manager says the saved one will be used. `cr forget <name> apikey|token` and the manager's **Forget the saved key/token** delete one. Removing a profile still deletes both. A kept secret is never used, printed by `cr apikey` or warned about. `import --force` reuses a kept secret too.
- **Live check** in the profile manager tests an API key or Claude token for real, like `cr check --live`, with the same progress checklist as the Vertex check.

### Fixed
- A missing home Claude folder, or a shared link whose home folder is gone, is now reported as a problem (in `cr status` and the tray) instead of being skipped silently.
- Settings changed at the same time by the CLI, the tray app, the MCP server and `cr auto --once` no longer overwrite each other: every change to `config.json` now takes a machine-wide lock, re-reads the file and saves it in one go.
- The tray's Problems list now explains every problem a sync or sharing change can report, instead of showing some under "Something needs attention": an entry a profile has of its own, a folder with its own files mixed into shared ones (with **Keep its own copy**), excluded plugins that stay on because the profile owns `settings.json` (with **Share it again**), links left in the old home folder, and a link that couldn't be removed when an item stopped being shared.
- Saving settings no longer fails with "Access to the path is denied" when another clauderoo window, an editor or antivirus has `config.json` open at that moment: the save waits briefly and tries again.

## [0.1.0] - 2026-11-17

First public release.

### Profiles and sessions
- Run Claude Code under several named profiles side by side, each with its own login and history.
- Your existing `~/.claude` becomes the home profile.
- Every profile shares plugins, skills, hooks, agents, commands, settings, `CLAUDE.md` and MCP servers from home.
- `cr start` / `cr run` start a session in this terminal, or in a new Windows Terminal tab with `--tab`.
- `cr default` picks the profile a plain `claude` uses.
- `cr own` / `cr share` let a profile keep its own copy of an item.
- `cr rename`, `cr remove` and `cr restore`: removed profiles are moved aside, never deleted.
- Folder mapping: `cr map`, `cr unmap` and `cr maps`. `cr start` with no name picks the profile mapped to the folder.
- `cr start --isolated` runs a profile without the shared plugins, skills, hooks, `CLAUDE.md` or MCP servers.
- `cr which` shows which profile this terminal or session uses.
- `cr sessions` and `cr resume <id> --as <profile>` continue a conversation under another profile. The tray has a **Continue a conversation…** picker.

### Sign-in providers
- Each profile can use its own Claude login, Google Vertex AI, an Anthropic API key, or a Claude token from `claude setup-token`.
- API keys and tokens are stored encrypted with DPAPI.
- `cr check` runs a read-only Vertex setup checklist, with all checks in parallel and live progress.
- Per-profile environment variables with `cr env`.

### Usage limits and auto-switch
- `cr usage` and the tray show each Claude-login profile's 5-hour and 7-day usage, reset times, per-model limits and plan.
- Auto-switch (`cr auto`, plus a tray setting) moves the default for new terminals to the next profile with room when one reaches its limit. A default you pick yourself is never overridden.

### Sharing and scripting
- `cr export` / `cr import`, plus window buttons, share profile settings (never secrets or logins), for example to onboard a colleague onto a Vertex project.
- `--json` output for `list`, `status`, `maps`, `which`, `check`, `usage`, `sessions` and `auto --once`.
- `cr mcp` is an MCP server, so a Claude session can list profiles, read usage, change the default, and delegate a prompt to another profile. Set it up with `cr mcp install` or **Use from Claude…**.

### App
- A tray app with status icons, a profile manager window, a Problems list with one-click fixes, and an update notice.
- `cr version`, `cr upgrade` and `cr uninstall`.
- Release builds from GitHub Actions, with a draft winget manifest.

[Unreleased]: https://github.com/DynamicsNinja/clauderoo/compare/v1.4.0...HEAD
[1.4.0]: https://github.com/DynamicsNinja/clauderoo/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/DynamicsNinja/clauderoo/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/DynamicsNinja/clauderoo/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/DynamicsNinja/clauderoo/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.9.0...v1.0.0
[0.9.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.8.1...v0.9.0
[0.8.1]: https://github.com/DynamicsNinja/clauderoo/compare/v0.8.0...v0.8.1
[0.8.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.4.2...v0.5.0
[0.4.2]: https://github.com/DynamicsNinja/clauderoo/compare/v0.4.1...v0.4.2
[0.4.1]: https://github.com/DynamicsNinja/clauderoo/compare/v0.4.0...v0.4.1
[0.4.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.3.2...v0.4.0
[0.3.2]: https://github.com/DynamicsNinja/clauderoo/compare/v0.3.1...v0.3.2
[0.3.1]: https://github.com/DynamicsNinja/clauderoo/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/DynamicsNinja/clauderoo/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/DynamicsNinja/clauderoo/releases/tag/v0.1.0
