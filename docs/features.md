# Features

The main window, the folder launcher, usage limits, auto-switch, the MCP server, the doctor and shell completion in detail.

[← Back to README](../README.md)

**Contents:** [Main window](#main-window) · [Folder launcher](#folder-launcher) · [Usage limits](#usage-limits) · [Auto-switch](#auto-switch) · [MCP server](#mcp-server) · [Doctor](#doctor) · [Shell completion](#shell-completion)

## Main window

Clauderoo has one window. Open it with `cr manage`, **Manage** in the tray flyout, or **Manage profiles…** in the right-click menu. It has a theme to match Windows: light, dark, or follow the system (see [Settings](#settings)).

**The tray.** A left click on the tray icon opens a flyout: a status line, a search box and a tile for each profile with its usage. Press the play button to start a session, or the **⋯** button for Start isolated session, Start in folder…, Open in VS Code…, Set as default and Profile settings…. **Folders**, **Conversations** and **Manage** open the launcher, the conversations page and the main window, and **Recent messages…** shows what clauderoo last told you. A right click opens a short menu instead: start the default profile, start an isolated session, open a folder, continue a conversation, manage profiles, a new profile, refresh usage, Settings and Exit. There is no double-click action.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/tray-flyout-dark.png">
    <img src="images/tray-flyout.png" width="372" alt="The tray flyout: a status line, a search box, one tile for each profile with its provider or usage, a menu button and a Start button, and the Folders, Conversations and Manage buttons below">
  </picture><br>
  <em>The flyout: one tile per profile, with its provider or usage.</em>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/tray-menu-dark.png">
    <img src="images/tray-menu.png" width="368" alt="The right-click menu: Start the default profile, Start isolated session, Open a folder, Continue a conversation, Manage profiles, New profile, Refresh usage, Settings and Exit">
  </picture><br>
  <em>The right-click menu.</em>
</p>

**The window.** The profiles are on the left, and the pages that belong to the app under them: **Folders & launcher**, **Conversations**, **Auto-switch** and **Settings**. **Ctrl+K** searches profiles, folders and pages, and **Ctrl+N** makes a new profile. A profile has a header with its account, usage, **Start session** and **Set as default**, and a **⋯** menu with **Rename…**, **Duplicate…** and **Remove** (also on a right click in the list, with F2 and Delete). **Remove** asks first, and the result line offers **Undo** until you do something else; after that, restore the profile from **Settings**. Then tabs:

- **Account:** the provider and the setup check (see [Providers](providers.md)).
- **Folders:** the projects that use the profile, where Start session opens, and **New shortcut…** to start Claude in a folder from a desktop icon, in a terminal or VS Code (for VS Code, optionally with Claude already running in its terminal), and whether to resume the previous conversation there, with your choice of 20 pictures in 20 colours for its icon, or any Fluent icon from **More icons…**. A folder that has a shortcut says so in the list, and **Edit shortcut…** changes it (see [Desktop shortcuts](#desktop-shortcuts)).
- **Environment:** the profile's own environment variables.
- **Sharing:** how each shared item reaches the profile, with a switch for each (see [Sharing](commands.md#sharing)).

**Folders & launcher** lists every mapped folder, grouped by profile, and holds the launcher hotkey. **Conversations** continues a past conversation under another profile (see [Sessions](commands.md#sessions)). **Auto-switch** is described [below](#auto-switch).

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/main-folders-dark.png">
    <img src="images/main-folders.png" width="683" alt="The main window on the Folders tab of the work profile: a mapped project folder with Add folder, Remove folder and Desktop shortcut buttons, and Open in terminal and Open in VS Code">
  </picture><br>
  <em>Folders: the projects that use a profile, where Start session opens, and a desktop shortcut for a folder.</em>
</p>

<p align="center">
  <img src="images/shortcut-icons.png" width="640" alt="Eight desktop-shortcut icons: code, rocket, leaf, cat, coffee, game, book and heart pictures in different colours"><br>
  <em>Shortcut icons: 20 pictures in 20 colours, so each shortcut is easy to tell apart on the desktop.</em>
</p>

### Desktop shortcuts

A shortcut always goes on the desktop, named after what it opens ("Terminal · work · app", "VS Code · work · app"). In the dialog:

- **Terminal app** (Terminal shortcuts): the host and shell it opens, such as **Windows Terminal · Windows PowerShell** or **Console window · Command Prompt**. Only what's installed is listed, and the choice is kept in the shortcut, so it doesn't change when you change `cr config terminal` or `cr config shell` later.
- **Pin to taskbar:** after **Create**, Windows asks "Pin to taskbar?"; choose **Yes** and the shortcut gets a taskbar button of its own. Each shortcut can be pinned, side by side. Windows always asks: an app can't pin itself without you. Right after a **No**, Windows doesn't ask again for a while; pin it from the desktop icon's right-click menu instead. This uses Windows' taskbar pinning for desktop apps (Windows 11 with the January 2026 update or later); on older versions, pin it by hand.

The icon carries a small badge in its corner: the real icon of the shell the shortcut runs, or of VS Code.

On the Folders page, a folder with a shortcut shows it after its path (for example "Terminal, desktop and taskbar"). Select it and choose **Edit shortcut…** (with a Terminal and a VS Code shortcut, pick one from the menu) to change any setting. **Save** updates the desktop shortcut and its taskbar pin, which keeps its place. Two things only the taskbar can do: unpin (right-click the button), and show a new name (a pinned shortcut keeps the name it was pinned with; unpin it and pin it again to show the new one).

**More icons…** in the shortcut dialog opens the icon picker, with every Fluent icon. Type to search them by name (for example "rocket" or "folder open"), then **Choose** (or double-click, or press Enter). The icon becomes the shortcut's picture in the colour you picked, and joins the dialog's tiles; a later pick replaces it.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/icon-picker-dark.png">
    <img src="images/icon-picker.png" width="420" alt="The Choose an icon window: a search box, the number of icons, a grid of Fluent icons with the first one selected, its name below, and Cancel and Choose">
  </picture><br>
  <em>More icons…: any Fluent icon for a desktop shortcut.</em>
</p>

### Settings

The **Settings** page (or **Settings…** in the right-click menu) holds the app's settings:

- **Theme:** System (follows Windows' app mode), Light or Dark. It changes every window at once.
- **Folder launcher hotkey:** the shortcut that opens **Open a folder…** from anywhere.
- **Start at sign-in:** run the tray when you sign in to Windows (the same as `cr autostart`).
- **Terminal** and **Shell:** where Start session opens Claude, and which shell runs in it (the same as `cr config terminal` and `cr config shell`).
- **Check for updates automatically**, and **Check for updates now** (**Check now…**).
- **Import profiles** from a file or a link, **Export profiles**, and **Restore removed profiles…**, which can also delete them permanently.
- **Connect Claude to clauderoo (MCP)** (**Connect…**), which shows the command to register the [MCP server](#mcp-server).
- **Check this PC…** (the [doctor](#doctor)), **Open profiles folder** and **About clauderoo**.

## Folder launcher

Press **Ctrl+Alt+C** anywhere (or pick **Folders** in the tray flyout, or **Open a folder…** in the right-click menu) to open the launcher. It lists your mapped folders, the ones you opened from it most recently first; the left pane filters them by profile and the search box by path or profile name.

| Key | What it does |
| --- | --- |
| Type | Search folders |
| Up / Down | Move through the folders, even while typing |
| Tab | Move between the search box, the profiles and the folders |
| Enter (or double-click) | Open the folder in a terminal tab |
| Ctrl+Enter | Open the folder in VS Code with Claude started in its terminal |
| Esc | Close |

**Previous** chooses what happens to the folder's last conversation: resume it, ask, or start a new one. The launcher remembers the profile filter, that choice and its size. To change the hotkey or turn it off, use the **Folder launcher hotkey** on the Settings page.

Ctrl+Alt+C is also a shortcut in some IDEs (Visual Studio's Debug › Call Stack, JetBrains' Extract Constant): while the tray runs, the launcher gets it first, so if you use it there, pick another combination under **Folder launcher hotkey** on the Settings page.

Folders get into the launcher through [folder mappings](commands.md#folders).

## Usage limits

For Claude-login profiles (home included), clauderoo shows how much of the subscription's 5-hour and 7-day windows is used, plus any per-model limits:

- **CLI:** `cr usage [name]` prints a table; `cr usage --json` prints the same as JSON. `cr list` adds a `5h/7d` column from the last reading.
- **Tray:** each profile's tile shows its 5-hour and 7-day bars (amber from the auto-switch threshold, or 70%, red from 90%) and when they reset, such as "resets 15:40". The refresh button in the flyout's header, or **Refresh usage** in the right-click menu, checks again right away and says how old the numbers are. The main window's profile list shows the same numbers.
- **Main window:** a **Usage** group shows a bar per window (green below 70%, amber from 70%, red from 90%), the reset time, the plan, when it was read ("as of") and a **Refresh** button.

Vertex, API-key and Claude-token profiles have no subscription limits to show. The CLI, the tray flyout and the main window say so, for example "Usage isn't tracked for Claude token.", and `--json` gives them the status `notTracked`. clauderoo never reads their sign-in file and never calls the usage service for them.

The tray checks every 5 minutes, or every 2 minutes for a profile with a session running. When the service asks it to slow down it waits at least 10 minutes, and after 3 failures in a row it waits longer each time, up to 30 minutes. Readings are kept in `%USERPROFILE%\.clauderoo\usage.json` (times, plan and percentages only, never a token).

clauderoo never refreshes a sign-in. When a profile's sign-in has expired, usage says so; start a session of that profile and Claude refreshes it.

The usage endpoint isn't documented by Anthropic. If it changes, usage shows as unavailable and everything else keeps working.

## Auto-switch

Auto-switch changes the default profile when the default reaches a share of its 5-hour or 7-day limit (90% unless you change it). From then on, new terminals use the new default. Sessions that are already running keep their profile.

- **Turning it on:** switch it on at the top of the **Auto-switch** page in the main window, or run `cr auto on`.
- **Threshold and order:** set them on the **Auto-switch** page (greyed out while auto-switch is off), where you tick the profiles to switch to and move them up or down, or with `cr auto --threshold 85 --order work,personal`. The threshold can be 6 to 100.
- **Which profile it picks:** the first profile in the order whose last reading is under 15 minutes old and has both windows more than 5 points below the threshold. With no order set, every Claude-login profile is tried in list order. Vertex and API-key profiles have no limits to check, so they are used only when you list them in the order. Claude-token profiles are never auto-switch targets, because their usage isn't tracked, so `cr auto --order` refuses them.
- **No flip-flopping:** after a switch, nothing changes for 10 minutes. clauderoo never switches back on its own.
- **Your choice wins:** when you set the default yourself (tray, main window, `cr default` or the MCP `set_default` tool), auto-switch leaves that profile alone, even if it is over the threshold, until it is back under the threshold. The next time it crosses, auto-switch acts again.
- **What the tray tells you:** a balloon such as "personal is at 92% of its 5-hour limit. New terminals now use work." When no other profile has room, a balloon says so once each time the default crosses the threshold. When the profile it switched away from has room again, a balloon says "personal has room again". Click it to make that profile the default again.
- **In the tray flyout:** a usage window at or above the threshold is shown in amber, or red from 90%. While auto-switch is off, only windows at 90% or more are coloured.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/main-auto-switch-dark.png">
    <img src="images/main-auto-switch.png" width="683" alt="The Auto-switch page: a switch to turn it on, the threshold at 90 percent of the 5-hour or 7-day limit, and the profiles to switch to with a tick each and Move up and Move down buttons">
  </picture><br>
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

**Registering it.** clauderoo never writes `~/.claude.json`. Run `cr mcp install`, or choose **Connect Claude to clauderoo (MCP)…** on the Settings page, and you get this command to run once in a terminal:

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

`cr doctor`, or **Check this PC…** on the Settings page, runs a read-only checklist of the machine and clauderoo's own state. It changes nothing: no sync, no config write, and the only program it runs is `claude --version`.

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
