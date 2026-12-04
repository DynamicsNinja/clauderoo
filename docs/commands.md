# Commands

Every clauderoo command, with its options and what it prints.

[← Back to README](../README.md)

**Contents:** [Profiles](#profiles) · [Sessions](#sessions) · [Terminals, shells and editors](#terminals-shells-and-editors) · [Folders](#folders) · [Providers and environment](#providers-and-environment) · [Export and import](#export-and-import) · [Sharing](#sharing) · [App](#app)

All commands work with either `clauderoo` or `cr`.

`list`, `status`, `maps`, `which`, `check`, `usage`, `sessions`, `env <name>`, `doctor`, `auto --once`, `removed`, `purge`, `shared` and `config` take `--json` for scripts; other commands refuse it. The output starts with `"schemaVersion": 1`. `check --json` has the same shape for every provider: `{ok, verified, message, items}`, where `items` is the Vertex checklist and is empty for other providers. An error goes to stderr as `{"schemaVersion":1,"error":"…"}`. Exit codes: 0 = success, 1 = error (including a failed check), 2 = unexpected error.

## Profiles

| Command | What it does |
| --- | --- |
| `init [--name <n>] [--home <path>]` | Set up clauderoo around your existing `~/.claude` |
| `add <name> [--from <profile>]` | Create a profile (names may use `a-z`, `0-9` and `-`). `--from` copies another profile's settings, as `clone` does |
| `clone <source> <new>` | Create a profile with the same provider, Vertex settings, environment variables and start folder, plus a copy of each item the source owns (for `mcpServers`, only the server list). The sign-in, conversations, folder mappings and any API key or token are never copied: an API-key or token profile's copy uses the Claude login until you set its secret with `cr provider <new> apikey\|token`. The main window's **Duplicate…** (in a profile's **⋯** menu) does the same |
| `startdir <name> [<dir> \| --clear]` | Show, set or clear the folder that **Start session** (tray and main window) opens the profile in. The folder must exist. Without one, sessions open in your user folder. `list` shows it |
| `list [--json]` | List profiles and the account each one is logged in with, plus the last known 5h/7d usage of Claude-login profiles |
| `usage [name] [--json]` | Show 5-hour and 7-day usage, reset times, plan and per-model limits for every profile, or just `name`. Fetches live and falls back to the last reading ("as of hh:mm") when offline or rate-limited. Vertex, API-key and Claude-token profiles show "Usage isn't tracked for …". `--json` prints `{profiles:[{name, status, plan, fetchedAt, windows:[{name, percent, resetsAt}], message}]}` |
| `rename <old> <new> [--force]` | Rename a profile. Its folder, config, secrets and env var move together. Close the profile's Claude sessions first and restart them with `cr start <new>`. `--force` skips the shared-plugin-records and running-session checks. Only sessions started by clauderoo are detected |
| `remove <name> [--force]` | Remove a profile. Its folder is moved, not deleted. Refuses while sessions of it started by clauderoo are running; `--force` overrides |
| `restore <name> [--at <id>]` | Bring back the most recently removed profile with that name, or the copy `removed` lists as `<id>` (e.g. `20261118-142501`). Its isolated folder comes back too. Refuses if the name is taken. Its saved provider comes back too; an API key or Claude token was deleted on removal and must be entered again |
| `removed [name] [--json]` | List removed copies of profiles: name, when it was removed, its id and its size. `--json` prints `{removed:[{name, id, removedAt, sizeBytes, hasProfile, hasIsolated}], totalBytes}` |
| `purge [name] [--at <id>] [--older-than <age>] [--all] [--yes] [--json]` | Permanently delete removed copies: all copies of `name` (or just `--at <id>`), every copy (`--all`), or those removed longer ago than `<age>` (`30d`, `2w`, `12h`, `90m`). Shows what will be deleted and the space freed, then asks; `--yes` skips the question (and is required with `--json`, which prints `{deleted, freedBytes, failed}`). Junctions inside are removed as links, so your shared home folders are never touched. This is the only command that really deletes profile data |
| `default <name>` / `default --clear` | Choose which profile plain `claude` uses in new terminals |
| `auto [on\|off] [--threshold N] [--order a,b,c]` | Turn [auto-switch](features.md#auto-switch) on or off, set the threshold (6 to 100, default 90) and the profiles to switch to, in order. With no arguments, it shows the current settings |
| `auto --once [--json]` | Check usage now and switch the default if it has reached the threshold. Exit codes: 0 switched, 2 nothing to do, 3 no other profile has room, 1 error. For Task Scheduler when the tray isn't running |

## Sessions

| Command | What it does |
| --- | --- |
| `start [name] [dir] [-- args]` | Run Claude for a profile in this terminal (`run` does the same). Without a name, the folder's mapping picks the profile, or else the default |
| `start [name] [dir] --tab [-- args]` | Open it in a new Windows Terminal tab instead (see [Terminals, shells and editors](#terminals-shells-and-editors)). With the default Command Prompt shell, prompts there can't contain `" % ! ;`; with PowerShell any text works |
| `start [name] [dir] --tab --terminal wt\|conhost --shell cmd\|pwsh\|powershell` | That tab's terminal and shell, over `config terminal` and `config shell`, for this launch only. Desktop shortcuts use this to keep the terminal they were made with |
| `start [name] [dir] [--previous last\|ask\|new]` | `--previous` resumes the latest conversation of that profile in that folder (`last`), asks first (`ask`), or starts fresh (`new`, the default). It also works with `run` and `--tab`. Headless runs (`claude -p`) aren't offered, and a conversation that may still be open in another window (written in the last two minutes, or a clauderoo-started Claude of that profile is running in that folder) is asked about even with `last`. It doesn't apply to `--isolated` runs |
| `start [name] [dir] --isolated` | Run with a separate config folder: no shared plugins, skills, hooks or MCP servers. A Claude login profile needs its own `/login` there once; other providers work right away |
| `which [--json]` | Show which profile this terminal is using, and why |
| `sessions [profile] [--json]` | List conversations across profiles (home's read-only, isolated folders included), newest first: id, profile, when, folder and your first prompt |
| `resume <id> --as <profile> [--isolated] [--tab] [-- args]` | Continue a conversation under another profile. The start of the id is enough. It's copied into that profile (a newer or bigger copy there is kept; an older one is saved as `.bak-<time>`), then Claude starts in the conversation's own folder with `--resume`. Anything after `--` is passed on to Claude. It can't copy into the home profile, because clauderoo never writes inside `~/.claude`; `--as <home> --isolated` works, since that folder is clauderoo's |

The tray does the same from **Conversations** in the flyout (or **Continue a conversation…** in the right-click menu), which opens the main window's Conversations page. The page lists conversations across your profiles (when, profile, folder and your first prompt; nothing else of a conversation is shown), with a search box and a profile filter. Pick one, choose **Continue as** and press **Continue**: the conversation is copied into that profile and Claude opens in a new tab, in the conversation's own folder, resumed. The home profile appears only as "(isolated)" there, because clauderoo never writes inside `~/.claude`. If the conversation's folder no longer exists, the page says so instead of starting.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/conversations-dark.png">
    <img src="images/conversations.png" width="683" alt="The main window on its Conversations page, listing past conversations from several profiles with the profile to continue as">
  </picture><br>
  <em>Continue a conversation: pick a past conversation from any profile and carry on with it under another.</em>
</p>

## Terminals, shells and editors

| Command | What it does |
| --- | --- |
| `config [--json]` | Show where new sessions open (`terminal`) and which shell runs them (`shell`) |
| `config terminal wt\|conhost` | `wt` (default): a new Windows Terminal tab, or a console window when Windows Terminal isn't installed. `conhost`: always a classic console window |
| `config shell cmd\|pwsh\|powershell` | The shell the new tab or window runs: Command Prompt (default), PowerShell 7 (`pwsh.exe`) or Windows PowerShell 5.1. It sets the profile's environment, runs `clauderoo run <profile>` and stays open afterwards |
| `wt-profiles [--remove]` | Add a Windows Terminal profile for each clauderoo profile, named "Claude · &lt;name&gt;", with its own tab colour and the profile's start folder. They appear in Windows Terminal's new-tab dropdown (open a new Windows Terminal window to see them). Once added, they follow `add`, `rename`, `remove`, `restore`, `import` and the shell setting. `--remove` takes them out again |
| `code [name] [dir] [--cursor \| --editor <exe>] [--claude [--previous last\|ask\|new]]` | Open VS Code on `dir` (default: the current folder) with the profile's environment, so the Claude Code extension in that window uses the profile. The profile is picked as `start` picks it. `--cursor` opens Cursor; `--editor` takes the path of another VS Code-based editor's `.exe` or `.cmd` launcher. `--claude` also adds a task to the folder's `.vscode/tasks.json` that starts Claude in VS Code's terminal under the same profile when the folder opens (only for windows opened this way, and only in that folder; VS Code asks once to allow automatic tasks). `--previous` (only with `--claude`) resumes the latest conversation of that profile in that folder (`last`), asks first (`ask`), or starts fresh (`new`, the default). If you commit `.vscode/tasks.json`, teammates without clauderoo see a failed task when they open the folder: add the file to `.gitignore` or don't commit it |

The same choices are on the main window's **Settings** page (**Terminal** and **Shell**), and each profile's **⋯** menu in the tray flyout has **Open in VS Code…** (it opens the profile's start folder, or asks for one).

**PowerShell and special characters.** With `pwsh` or `powershell`, the tab gets its commands as one encoded block that neither Windows Terminal nor Command Prompt reads, and every value in it is a quoted literal. So prompts and folders may contain any character, including `" % ! ; & '`. With `cmd`, the old limits stay.

**VS Code and a running instance.** `code` needs VS Code's `code` command on `PATH` (the installer's "Add to PATH" option). It always asks VS Code for a new window and never changes your user environment. VS Code runs one process for all its windows. A new window gets the variables of the command that opened it, but VS Code can keep variables from its first start that the new command doesn't set. So:

- A folder that's already open in VS Code is only brought to the front, and keeps the profile it was opened with. Close that window first.
- Variables a profile sets always win, but a variable it doesn't set can carry over from VS Code's first start. The home profile has no `CLAUDE_CONFIG_DIR`, and only Claude-token profiles set a token. If VS Code was first started by `cr code` for another profile, a home-profile window (or a window of a profile without a token) may still use that profile. Quit VS Code completely and run `cr code` again. `cr code` says so when VS Code was already running.

With `--claude`, the terminal sets the profile itself, so leftovers from VS Code's first start don't affect Claude there.

The task `--claude` adds to `.vscode/tasks.json` closes its terminal when there is nothing to start, so opening the folder any other way leaves nothing behind. A `tasks.json` that already has the task from an earlier version is left as it is. Committing `.vscode/tasks.json` means teammates without clauderoo see a failed task when they open the folder, so add it to `.gitignore` or don't commit it.

## Folders

| Command | What it does |
| --- | --- |
| `map <name> [dir]` | Use the profile for `dir` (default: the current folder) and every folder inside it |
| `unmap [dir]` | Remove a folder mapping |
| `maps [--json]` | List folder mappings |

The longest mapped folder wins. When you `cr start` in a folder that isn't mapped, clauderoo offers to map it to the profile you're starting (**Y**es, **n**o, or ne**v**er ask for this folder). When you name a profile other than the one the folder is mapped to, it asks first: **y** starts yours anyway, Enter starts the mapped profile instead, **r** remaps the folder to yours. Only `cr start` in a real console asks; `cr run`, new tabs, the tray and scripts never do.

Mappings follow a profile when it's renamed and are dropped when it's removed. You can also edit them on the **Folders** tab of a profile in the main window.

To open a mapped folder from anywhere, use the [folder launcher](features.md#folder-launcher) (**Ctrl+Alt+C**).

## Providers and environment

See [Providers](providers.md) for how each provider signs in and how to set up Vertex AI.

| Command | What it does |
| --- | --- |
| `provider <name> login\|vertex\|apikey\|token` | Choose how a profile signs in. `vertex` takes `--project`, `--region` and optionally `--sonnet`, `--opus` and `--haiku`. `apikey` prompts for the key. `token` prompts for a token from `claude setup-token`. A key or token saved earlier is kept when you switch provider: an empty answer or `--keep` uses it again, `--new` always asks for a new one |
| `forget <name> apikey\|token` | Delete the profile's saved API key or Claude token (and its saved-at file). The provider isn't changed |
| `env <name> [set A=1 B=2 \| unset A] [--json]` | Show, set or unset a profile's environment variables. `env <name> --json` prints `{"schemaVersion":1,"profile":…,"env":{"NAME":"value"}}` with the names exactly as set |
| `check <name> [--live] [--json]` | Check that the profile's sign-in works. For a Vertex profile it runs the full setup checklist. For an API-key or Claude-token profile, `--live` tests the secret for real (see [Checking keys and tokens](providers.md#checking-keys-and-tokens)). Exits with code 1 if anything fails |
| `apikey <name>` | Print the profile's API key. This is what Claude's `apiKeyHelper` runs. A key kept from before a provider switch isn't printed |

## Export and import

| Command | What it does |
| --- | --- |
| `export <file> [names…] [--no-env] [--force]` | Save profile settings (provider, Vertex project and models, environment, owned items, start folder) and folder mappings to a file. Without names, every profile except home is exported. An existing file is only replaced with `--force` |
| `import <file\|https-url> [--force] [--yes] [--header <name> \| --header-env <name>=<ENVVAR>]` | Create the profiles in an export and add their folder mappings. Existing profiles are skipped and listed; `--force` updates them instead. A link is downloaded, previewed, and imported only after you answer `y` (or with `--yes`). `--header` asks for one header's value (hidden); `--header-env` reads it from an environment variable |

Import only files from people you trust: environment variables and folder mappings take effect in new sessions.

Exports never contain API keys, tokens, logins, usage data or the home flag. Environment values are written as plain text, so check the file before sharing it, or leave them out with `--no-env`. API-key and token profiles are imported with the Claude login; the import lists them, and you set the secret with `cr provider <name> apikey` or `cr provider <name> token`. With `--force`, an existing profile that has a matching key or token kept from an earlier provider switch uses it again.

Folder mappings in the file are added for new and existing profiles alike, even without `--force`; a folder already mapped to another profile is skipped. With `--force`, an import also:

- updates the settings of profiles that already exist (provider, Vertex project and models, environment, start folder);
- re-points folders that are already mapped to another profile;
- keeps the provider of a profile that signs in with an API key or token, so its sign-in never changes under you.

An import only ever adds owned items. It never gives a profile's own copies back to home, with or without `--force`. A start folder that doesn't exist on this machine is left out and reported. The summary lists what was created, updated and mapped, the names (never the values) of the environment variables that arrived, and anything skipped.

The main window's **Settings** page has the same two actions. **Export profiles** lets you pick every profile except home or only one, and whether to include environment variables (with a plain-text warning), then asks where to save the file (`clauderoo-profiles.json`, or `clauderoo-<name>.json` for one profile). **Import profiles › From a file…** opens a file, asks "Update profiles that already exist? Choose No to skip them.", and then shows the same summary.

**Importing from a link.** `cr import https://…` downloads a shared export instead of reading a file. Only `https://` links work. A GitHub file page or a gist link is turned into its raw download. The download is capped at 1 MB and 30 seconds. clauderoo shows what the import would do, then asks `Import this? [y/N]`. Only `y` or `yes` (in any case) imports; anything else imports nothing, and declining exits with code 1. Without a console, add `--yes`. A command whose input or output is redirected (a script, a pipe or a file) counts as having no console.

```
cr import https://github.com/acme/team-config/blob/main/clauderoo.json
cr import "https://acct.blob.core.windows.net/cfg/team.json?sv=2024-11-04&sig=…"
cr import https://config.acme.dev/clauderoo.json --header-env x-api-key=TEAM_CONFIG_KEY
```

A key can go in the link (an Azure SAS link, for example) or in one header. Output and the log only show the link up to its path, then `?…`, so the key in a link is never printed. The header's value is never printed, logged or saved, and it is sent only to the link's own host, never after a redirect to another host. `--header <name>` asks for the value without echoing it, so it needs a console (input and output not redirected). `--header-env <name>=<ENVVAR>` reads it from an environment variable, which works in scripts too.

> **Warning:** a key you type in a link is saved in your shell history. Prefer `--header-env` when the server accepts a header.

On the Settings page, **Import profiles › From a link…** does the same: paste the link, optionally fill in a header name and its (masked) value, tick **Update existing profiles** if you want `--force`, press **Preview**, then **Import** or **Cancel**. Changing anything after Preview (the link, the header or the tick) needs a new Preview.

**Onboarding a colleague on Vertex.**

1. Export the Vertex profile with `cr export vertex.json work`, or choose **Only work** under **Export profiles** on the Settings page.
2. Your colleague imports it (`cr import vertex.json`, or **Import profiles › From a file…** on the Settings page).
3. They sign in to gcloud (**Sign in to Google…** on the profile's Account tab, or `gcloud auth application-default login`).
4. They run **Check setup** (`cr check <name>`) to confirm everything works.

## Sharing

See [Sharing model](how-it-works.md#sharing-model) for how shared items reach each profile.

| Command | What it does |
| --- | --- |
| `own <name> <item>` | Give a profile its own copy of a shared item |
| `share <name> <item>` | Go back to sharing that item from the home profile |
| `exclude <name> <item>/<entry>` | Leave one entry of a shared item out of a profile, e.g. `skills/my-skill`, `agents/reviewer.md`, `mcpServers/github` or `plugins/name@marketplace`. Allowed (with a warning) for an entry home doesn't have yet. `exclude <name>` lists what the profile leaves out |
| `include <name> <item>/<entry>` | Share an excluded entry with the profile again |
| `shared [list] [--json]` | List the shared files and folders, built-in and added |
| `shared add <name> [--dir\|--file]` | Share another file or folder of the home profile (directly inside `~/.claude`) with every profile. `--dir`/`--file` is needed only when it isn't there yet. A profile that already has its own item of that name keeps it |
| `shared remove <name>` | Stop sharing an added item. Each profile's link is removed; a copied file or an owned folder stays as the profile's own. Built-in items can't be removed |

In the main window, select a profile and open its **Sharing** tab to see how each shared item reaches it (shared from home, its own copy, or shared with some entries left out). A switch on each row makes the profile's own copy (**Own**) or shares it again, and **Choose what's shared…** picks the entries to leave out (the same as `exclude`/`include`).

## App

| Command | What it does |
| --- | --- |
| `manage` | Open the main window |
| `status [--json]` | Show the default profile and any problems (including a missing home Claude folder or a Claude token near the end of its one-year life) |
| `home [<path>]` | Show the home profile's Claude folder, or point clauderoo at `<path>` after `~/.claude` moved. The folder must look like a Claude config folder (`settings.json`, `.credentials.json`, `projects`, `plugins`…). clauderoo only reads it: every profile's shared links are moved to it and synced again |
| `logs [--path] [--tail N]` | Show the last N lines of the clauderoo log (default 50), or with `--path` just where it is. See [Log file](how-it-works.md#log-file) |
| `doctor [--json]` | Check this machine's setup without changing anything. See [Doctor](features.md#doctor) |
| `completion powershell\|bash` | Print a tab-completion script. See [Shell completion](features.md#shell-completion) |
| `tray` | Start the tray app |
| `autostart on\|off` | Start the tray app when you log in, or stop doing so |
| `install [--no-tray]` | Copy clauderoo to `%LOCALAPPDATA%\clauderoo`, add it to `PATH` and start the tray app. On a first install it also does what `init` does and opens the main window. A running tray app restarts on the new version instead. `--no-tray` leaves the tray app alone (setup still happens) |
| `version` | Print the installed version (`--version` works too) |
| `upgrade [--check]` | Install the latest GitHub release after verifying its SHA256. `--check` only says whether a newer one exists. Builds not made from a release can't upgrade |
| `uninstall [--yes] [--purge]` | Turn off autostart, remove clauderoo from `PATH` and delete the install folder. Asks whether to clear the default profile; `--yes` clears it without asking. Profile data is kept unless you add `--purge`, which also deletes `%USERPROFILE%\.clauderoo` (including `.clauderoo\icons`, so desktop shortcuts made with a picked icon lose it) after you type `delete` to confirm (`--yes` skips that). Purge removes junctions as links, never what they point to, and never touches `~/.claude`. Quit the tray app and close clauderoo's Claude sessions first |
| `mcp` | Run clauderoo's MCP server over stdio. Claude Code starts it; you don't run it yourself. See [MCP server](features.md#mcp-server) |
| `mcp install` | Print the `claude mcp add` command that registers the server, and copy it to the clipboard. It never runs it |
