# Features

The profile manager, the folder launcher, usage limits, auto-switch, the MCP server, the doctor and shell completion in detail.

[← Back to README](../README.md)

**Contents:** [Profile manager window](#profile-manager-window) · [Folder launcher](#folder-launcher) · [Usage limits](#usage-limits) · [Auto-switch](#auto-switch) · [MCP server](#mcp-server) · [Doctor](#doctor) · [Shell completion](#shell-completion)

## Profile manager window

Open it with `cr manage`, or **Manage profiles…** in the tray. It has a header with the profile's account, usage, **Start session** and **Set as default**, then tabs:

- **Account:** the provider and the setup check (see [Providers](providers.md)).
- **Folders:** the projects that use the profile, where Start session opens, and **Desktop shortcut…** to start Claude in a folder from an icon, in a terminal or VS Code (for VS Code, optionally with Claude already running in its terminal), and whether to resume the previous conversation there, with your choice of 20 pictures in 20 colours for its icon.
- **Environment:** the profile's own environment variables.
- **Sharing:** how each shared item reaches the profile (see [Sharing](commands.md#sharing)).

The **File** menu renames, duplicates, removes, imports, exports and restores profiles (**Restore removed profiles…** can also delete them permanently); **Tools** has **Auto-switch…** and the MCP setup.

<p align="center">
  <img src="images/profiles-folders.png" width="640" alt="Profiles window on the Folders tab of the work profile: a mapped project folder with Add folder, Remove folder and Desktop shortcut buttons, and where Start session opens"><br>
  <em>Folders: the projects that use a profile, where Start session opens, and a desktop shortcut for a folder.</em>
</p>

<p align="center">
  <img src="images/shortcut-icons.png" width="640" alt="Eight desktop-shortcut icons: code, rocket, leaf, cat, coffee, game, book and heart pictures in different colours"><br>
  <em>Shortcut icons: 20 pictures in 20 colours, so each shortcut is easy to tell apart on the desktop.</em>
</p>

## Folder launcher

Press **Ctrl+Alt+C** anywhere (or pick **Open a folder…** in the tray menu) to open the launcher. It lists your mapped folders, the ones you opened from it most recently first; the left pane filters them by profile and the search box by path or profile name.

| Key | What it does |
| --- | --- |
| Type | Search folders |
| Up / Down | Move through the folders, even while typing |
| Tab | Move between the search box, the profiles and the folders |
| Enter (or double-click) | Open the folder in a terminal tab |
| Ctrl+Enter | Open the folder in VS Code with Claude started in its terminal |
| Esc | Close |

**Previous** chooses what happens to the folder's last conversation: resume it, ask, or start a new one. The launcher remembers the profile filter, that choice and its size. To change the hotkey or turn it off, use **Settings › Folder launcher hotkey…** in the tray menu.

Ctrl+Alt+C is also a shortcut in some IDEs (Visual Studio's Debug › Call Stack, JetBrains' Extract Constant): while the tray runs, the launcher gets it first, so if you use it there, pick another combination under **Settings › Folder launcher hotkey…** in the tray menu.

Folders get into the launcher through [folder mappings](commands.md#folders).

## Usage limits

For Claude-login profiles (home included), clauderoo shows how much of the subscription's 5-hour and 7-day windows is used, plus any per-model limits:

- **CLI:** `cr usage [name]` prints a table; `cr usage --json` prints the same as JSON. `cr list` adds a `5h/7d` column from the last reading.
- **Tray:** each profile line reads `name · account · 5h 42% · 7d 63%` (amber from the auto-switch threshold, or 70%, red from 90%), and its submenu lists each window with its reset time, such as "5-hour: 42%, resets 15:40". **Refresh usage** checks again right away and says how old the numbers are. The profile manager's list shows the same numbers.
- **Profile manager:** a **Usage** group shows a bar per window (green below 70%, amber from 70%, red from 90%), the reset time, the plan, when it was read ("as of") and a **Refresh** button.

Vertex, API-key and Claude-token profiles have no subscription limits to show. The CLI, the tray submenu and the profile manager say so, for example "Usage isn't tracked for Claude token.", and `--json` gives them the status `notTracked`. clauderoo never reads their sign-in file and never calls the usage service for them.

The tray checks every 5 minutes, or every 2 minutes for a profile with a session running. When the service asks it to slow down it waits at least 10 minutes, and after 3 failures in a row it waits longer each time, up to 30 minutes. Readings are kept in `%USERPROFILE%\.clauderoo\usage.json` (times, plan and percentages only, never a token).

clauderoo never refreshes a sign-in. When a profile's sign-in has expired, usage says so; start a session of that profile and Claude refreshes it.

The usage endpoint isn't documented by Anthropic. If it changes, usage shows as unavailable and everything else keeps working.

## Auto-switch

Auto-switch changes the default profile when the default reaches a share of its 5-hour or 7-day limit (90% unless you change it). From then on, new terminals use the new default. Sessions that are already running keep their profile.

- **Turning it on:** tick **Settings → Auto-switch at 90% usage** in the tray, use **Tools › Auto-switch…** in the profile manager, or run `cr auto on`.
- **Threshold and order:** set them in the **Auto-switch…** dialog, or with `cr auto --threshold 85 --order work,personal`. The threshold can be 6 to 100.
- **Which profile it picks:** the first profile in the order whose last reading is under 15 minutes old and has both windows more than 5 points below the threshold. With no order set, every Claude-login profile is tried in list order. Vertex and API-key profiles have no limits to check, so they are used only when you list them in the order. Claude-token profiles are never auto-switch targets, because their usage isn't tracked, so `cr auto --order` refuses them.
- **No flip-flopping:** after a switch, nothing changes for 10 minutes. clauderoo never switches back on its own.
- **Your choice wins:** when you set the default yourself (tray, profile manager, `cr default` or the MCP `set_default` tool), auto-switch leaves that profile alone, even if it is over the threshold, until it is back under the threshold. The next time it crosses, auto-switch acts again.
- **What the tray tells you:** a balloon such as "personal is at 92% of its 5-hour limit. New terminals now use work." When no other profile has room, a balloon says so once each time the default crosses the threshold. When the profile it switched away from has room again, a balloon says "personal has room again". Click it to make that profile the default again.
- **In the tray menu:** a usage window at or above the threshold is shown in amber, or red from 90%. While auto-switch is off, only windows at 90% or more are coloured.

<p align="center">
  <img src="images/auto-switch.png" width="400" alt="Auto-switch settings with the threshold and the order of profiles to switch to"><br>
  <em>Auto-switch: move the default to another profile when it nears a usage limit.</em>
</p>

The tray decides each time it checks usage, every 2 to 5 minutes. When the tray isn't running, `cr auto --once` fetches usage, decides and switches once. To run it on a schedule, use `cr auto --schedule on [--every <minutes>]` (default every 10 minutes). It creates a Task Scheduler task named `clauderoo auto-switch` for your user only: no administrator rights, no stored password, and it runs only while you're signed in. The task runs `clauderoow.exe --auto-once`, which runs `clauderoo auto --once` without opening a console window. Its exit code shows as the task's **Last Run Result**. `cr auto --schedule off` removes the task, and `cr auto --schedule` on its own says whether it is set up. The exit codes are:

| Exit code | Meaning |
| --- | --- |
| 0 | Switched the default |
| 2 | Nothing to do (or auto-switch is off, or the default was chosen by hand) |
| 3 | The default is at the threshold, but no other profile has room |
| 1 | Error |

Every clauderoo command, `cr auto --once` included, also exits with 2 on an unexpected error (a bug or an unforeseen failure), with the message on stderr. To tell that apart from "nothing to do", check that stderr is empty, or use `--json`: a real result is a JSON document on stdout with an `action` of `switched`, `none` or `noTarget`, and an error is `{"schemaVersion":1,"error":"…"}` on stderr.

`--json` prints `{"schemaVersion": 1, "action", "from", "to", "reason"}` instead of plain text. The switch state (last switch time, which profile it switched from, and a profile chosen by hand) is kept in `%USERPROFILE%\.clauderoo\autoswitch.json`.

## MCP server

`cr mcp` is an MCP server (stdio, JSON-RPC 2.0) that gives Claude Code these clauderoo tools:

| Tool | What it does |
| --- | --- |
| `list_profiles` | Each profile's name, provider, account or Vertex project, whether it's the default, its running sessions and its last saved usage. Uses no quota |
| `usage {profile?}` | 5-hour and 7-day usage for one profile or all of them. Uses no quota. A reading under 2 minutes old is reused, each profile is checked at most once every 2 minutes, and a rate limit is waited out for at least 10 minutes |
| `set_default {profile}` | Make a profile the default for new terminals. It counts as choosing the default yourself, so auto-switch leaves it alone |
| `delegate {profile, prompt, cwd?}` | Run a one-shot `claude -p` under another profile and return its output |
| `which_profile` | Which profile this session runs under, and how that was decided (like `cr which`). Uses no quota |
| `list_sessions {profile?, limit?}` | Running sessions started by clauderoo and recent conversations (id, profile, folder, time, first prompt), newest first; `limit` is 1 to 200, default 20. Uses no quota |
| `check_profile {profile, live?}` | The read-only sign-in check (like `cr check`). A Vertex profile gets the full checklist, which sends one tiny prompt per model; `live: true` tests an API key (no quota) or a Claude token (a few tokens). One check runs at a time |

**Registering it.** clauderoo never writes `~/.claude.json`. Run `cr mcp install`, or choose **Tools › Connect Claude to clauderoo (MCP)…** in the profile manager, and you get this command to run once in a terminal:

```powershell
claude mcp add --scope user clauderoo -- "%LOCALAPPDATA%\clauderoo\cr.exe" mcp
```

Run it from a terminal using your home profile. Every profile then gets it through the shared MCP servers.

**What `delegate` will and won't do:**

- The prompt goes to `claude` on **stdin**. It is never on the command line, so it can't be read as a `claude` option. Prompts with a NUL character or over 100 KB are refused.
- The run uses the **target profile's own permissions** and allow-list. `-p` can't ask, so anything that would need your approval is denied. clauderoo never passes `--dangerously-skip-permissions` or any `--permission-mode`.
- It runs with `--strict-mcp-config` and an empty MCP config, so it can't load MCP servers, clauderoo's included.
- It refuses the profile the calling session runs under, when that session was started by clauderoo (`CLAUDEROO_PROFILE`).
- The run doesn't inherit the calling session's provider, model or account: variables such as `CLAUDE_CODE_USE_VERTEX`, `ANTHROPIC_API_KEY`, `ANTHROPIC_BASE_URL`, `ANTHROPIC_MODEL`, any variable a profile sets with `cr env`, and every `CLAUDECODE*` and `CLAUDE_CODE_*` variable are removed. The one exception is `CLAUDE_CODE_GIT_BASH_PATH`, which only says where Git Bash is installed. Only the target profile's own settings apply.
- It refuses these working folders (`cwd`), matched by name and by real location (through junctions and links):
  - your user folder itself, and every folder above it, such as `C:\Users` and `C:\`;
  - `~/.clauderoo`, `~/.claude` (or the home profile's folder), `~/.ssh` and `%APPDATA%\gcloud`, anything inside them, and any folder that contains one of them;
  - network (UNC) folders, and folders whose real location can't be resolved.

  The default is the server's working folder.
- At most **2** delegated runs are in progress at once. A third gets "2 delegated runs are already in progress; try again when one finishes."
- It uses the **target account's quota**.
- It stops after **10 minutes** and kills the run's process tree. Runs also stop when the MCP client goes away.
- Output is cut to 100 KB per stream, and the target's sign-in and setup tokens are scrubbed from it.

## Doctor

`cr doctor`, or **Settings › Check this PC…** in the tray, runs a read-only checklist of the machine and clauderoo's own state. It changes nothing: no sync, no config write, and the only program it runs is `claude --version`.

1. clauderoo is set up and `config.json` can be read.
2. Claude Code is on `PATH`, and its version.
3. Windows Terminal (`wt.exe`) is installed. Without it, `--tab` and the tray open a plain console window.
4. gcloud is installed (only checked when a profile uses Vertex AI).
5. clauderoo is installed in `%LOCALAPPDATA%\clauderoo`, and that folder is on your user `PATH`.
6. The home profile's folder exists.
7. clauderoo's MCP server is registered in the home profile's `.claude.json`, and points to a program that exists.
8. The default profile exists, and new terminals use it (`CLAUDE_CONFIG_DIR`).
9. For each profile, every shared-folder junction resolves to the home profile's folder. A broken (dangling) link is a failure.

The checks run in parallel and each line prints as it finishes, like `cr check`. `--json` prints `{"schemaVersion":1,"ok","message","items":[{"key","label","status","hint","detail"}]}`. The exit code is 1 if anything failed.

## Shell completion

`cr completion powershell` and `cr completion bash` print a script that completes commands, their flags and your profile names (the script asks `cr` for the names each time, so new profiles appear straight away).

**PowerShell:** add this line to your profile (`notepad $PROFILE`):

```powershell
cr completion powershell | Out-String | Invoke-Expression
```

**Git Bash:** add this line to `~/.bashrc`:

```bash
eval "$(cr completion bash | tr -d '\r')"
```

Open a new terminal afterwards. Both work for `cr`, `clauderoo`, `cr.exe` and `clauderoo.exe`.
