<p align="center">
  <img src="docs/images/logo.png" width="96" alt="clauderoo logo">
</p>

<h1 align="center">clauderoo</h1>

<p align="center">
  <strong>Run Claude Code under several accounts on Windows, side by side.</strong><br>
  You get a CLI and a tray app, one profile per account, and shared plugins, skills, settings and MCP servers.
</p>

<p align="center">
  <a href="https://github.com/DynamicsNinja/clauderoo/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/DynamicsNinja/clauderoo/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/DynamicsNinja/clauderoo/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/DynamicsNinja/clauderoo?include_prereleases"></a>
  <img alt="Platform: Windows" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-green"></a>
</p>

---

https://github.com/user-attachments/assets/1208a542-f2ae-4c5b-a4b4-d3c86fe05162

```powershell
cr start personal      # your own Claude account, in this terminal
cr start work          # your company's Vertex AI project, in another terminal, at the same time
```

## Contents

- [Why](#why) · [Features](#features) · [Screenshots](#screenshots)
- [Requirements](#requirements) · [Installation](#installation) · [Quick start](#quick-start) · [Vertex AI only](#only-vertex-ai-at-work-no-claude-subscription)
- [Limitations and non-goals](#limitations-and-non-goals)
- [Documentation](#documentation): [Commands](#commands) · [Providers](#providers) · [How it works](#how-it-works) · [Development](#development)
- [Contributing](#contributing) · [Security](#security) · [Support](#support) · [License](#license)

## Why

Claude Code keeps its login, history and settings in one folder (`~/.claude`). If you use one account for work and another at home, you have to log out and back in each time you switch. You also can't have both open at once.

clauderoo gives each account its own **profile**, a separate config folder with its own login and history. Everything you've set up once is shared: plugins, skills, hooks, agents, commands, `settings.json`, `CLAUDE.md` and MCP servers. Your existing `~/.claude` becomes the **home** profile and clauderoo never writes to it.

## Features

- **Side-by-side sessions.** Run `work` and `personal` in different terminals at the same time.
- **Four ways to sign in.** A profile's own Claude login, a **Claude token** from `claude setup-token`, **Google Vertex AI** or an Anthropic **API key**. Keys and tokens are stored encrypted with Windows DPAPI. [Providers](docs/providers.md)
- **Shared setup.** Shared folders are linked with junctions, and shared files are copied one way from home, with a backup made before anything is overwritten. Leave single entries out per profile, or run `--isolated` with nothing shared. [How it works](docs/how-it-works.md#sharing-model)
- **Folder mapping and launcher.** Map a folder to a profile and `cr start` there picks it without a name. Press Ctrl+Alt+C anywhere to open a mapped folder in a terminal or VS Code. [Folder launcher](docs/features.md#folder-launcher)
- **Default profile.** Pick which profile a plain `claude` uses in new terminals.
- **Import from a link.** `cr import https://…` downloads a team's shared profiles, shows what it will create and asks first. [Export and import](docs/commands.md#export-and-import)
- **Tray app and main window.** Click the tray icon for a flyout to start sessions, switch the default and see problems at a glance (the icon shows a badge when something needs attention); right-click it for a short menu. One window, in a light or dark theme, holds your profiles, folders, conversations, auto-switch and settings. Make desktop shortcuts for a folder, and rename, duplicate, export, import or restore profiles. [Main window](docs/features.md#main-window)
- **Usage limits.** See each Claude-login profile's 5-hour and 7-day usage (and per-model limits) with `cr usage`, in the tray flyout and in the main window. [Usage limits](docs/features.md#usage-limits)
- **Auto-switch.** When the default profile nears a usage limit, new terminals move to another profile that has room. [Auto-switch](docs/features.md#auto-switch)
- **Continue a conversation under another profile.** `cr resume <id> --as <profile>`, or pick one in the tray. [Sessions](docs/commands.md#sessions)
- **Vertex setup check.** A read-only checklist covers gcloud, sign-in, IAM permission, leftover environment variables and a live test of each model. [Check setup](docs/providers.md#check-setup)
- **MCP server.** `cr mcp` lets a Claude session list your profiles, check their usage, change the default and hand a one-shot prompt to another profile. [MCP server](docs/features.md#mcp-server)
- **Safe by design.** Removed profiles are moved, never deleted. Login tokens are read in memory only and never written, copied, logged or shown. [Safety guarantees](docs/how-it-works.md#safety-guarantees)

## Screenshots

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/main-window-dark.png">
    <img src="docs/images/main-window.png" width="683" alt="The main window on the home profile: the profile list and the app pages on the left, and on the right the profile's account, Start session and the ⋯ menu, usage bars for the 5-hour, 7-day and Opus windows, then the Account, Folders and Sharing tabs">
  </picture><br>
  <em>The main window: every profile at a glance, with its account, usage, plan and running sessions. Light or dark.</em>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/tray-flyout-dark.png">
    <img src="docs/images/tray-flyout.png" width="372" alt="The tray flyout: a status line, a search box, one tile per profile with its provider or usage, a menu button and a Start button, and the Folders, Conversations and Manage buttons below">
  </picture><br>
  <em>Tray flyout (left click): start a session in any profile, or type to find a profile or folder.</em>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/shortcut-dialog-dark.png">
    <img src="docs/images/shortcut-dialog.png" width="443" alt="Desktop shortcut dialog for the work profile: folder C:\src\api, opens in VS Code with Claude started in its terminal, resumes the last conversation, and a code picture in blue picked as the icon">
  </picture><br>
  <em>Desktop shortcut: open a folder in a terminal or VS Code under a profile, resume its last conversation, and pick an icon.</em>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/launcher-dark.png">
    <img src="docs/images/launcher.png" width="523" alt="Open a folder window: a search box, All profiles and each profile with its usage or provider on the left, and the mapped folders with their paths and when each was last used on the right, above the Previous choice and the Terminal and VS Code buttons">
  </picture><br>
  <em>Folder launcher: pick a mapped folder and open it in a terminal or VS Code.</em>
</p>

More screenshots are in the [docs](#documentation).

## Requirements

| | |
| --- | --- |
| OS | Windows 10 or 11 (x64) |
| Runtime | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). `install.cmd` and winget install it for you. Building from source needs the .NET 10 SDK |
| Claude Code | `claude` on your `PATH`. If it's missing, `install.cmd` and the tray app offer to install it with [Anthropic's installer](https://code.claude.com/docs/en/setup) |
| Optional | [Windows Terminal](https://aka.ms/terminal) for `--tab`; [Google Cloud CLI](https://cloud.google.com/sdk/docs/install) for Vertex profiles |

## Installation

### Install from Releases

Download `clauderoo-<version>-win-x64.zip` from the GitHub Releases page, unzip it and double-click **`install.cmd`** in the unzipped folder.

If the .NET 10 Desktop Runtime is missing, `install.cmd` installs it first. It uses winget when available, and otherwise downloads Microsoft's installer and checks that Microsoft signed it. Windows asks for permission before installing it. If Claude Code isn't installed, `install.cmd` asks whether to install it with Anthropic's installer (`irm https://claude.ai/install.ps1 | iex`). Then it runs `clauderoo.exe install`. If you already have the runtime, you can run `.\clauderoo.exe install` yourself instead.

Windows may warn before running `install.cmd`, because it came from the internet and isn't code-signed: choose **Run** (or **More info › Run anyway**). Options, when you run it from a terminal: `install.cmd -NoTray` doesn't start the tray app, and `install.cmd -NoClaude` doesn't offer to install Claude Code.

The release also has a `.sha256` file if you want to check the download yourself.

### Build from source

Publish both projects as single-file builds into one folder, then run the installer from that folder:

```powershell
git clone https://github.com/DynamicsNinja/clauderoo.git
cd clauderoo
dotnet publish src\Clauderoo.Cli  -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o publish
dotnet publish src\Clauderoo.Tray -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o publish
publish\clauderoo.exe install
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for building and testing a change.

### What gets installed

Both ways, `install` copies three programs to `%LOCALAPPDATA%\clauderoo` and adds that folder to your user `PATH`:

| File | What it is |
| --- | --- |
| `clauderoo.exe` | The CLI |
| `cr.exe` | Short alias: `cr start work` is the same as `clauderoo start work` |
| `clauderoow.exe` | The tray app and its main window, without a console window |

On a first install, it also sets clauderoo up (your `~/.claude` becomes the home profile, `personal`) and opens the main window, so you can add or import a profile. Then it starts the tray app. If the tray app is already running, it restarts on the new version. Pass `--no-tray` if you don't want this. Open a new terminal afterwards so the `PATH` change takes effect.

**Upgrading:** from a release install, run `cr upgrade`. It downloads the latest release, checks its SHA256 and runs its installer. The tray app also checks every 6 hours and offers "Update to vX" in its flyout and menu (turn this off on the **Settings** page, where **Check for updates now…** checks right away); clicking it shows the download and install in a window and restarts the tray on the new version. `cr upgrade` restarts a running tray too. From a source build, pull, publish again and rerun `publish\clauderoo.exe install`. Running copies are moved aside and replaced, and if copying fails the old version is put back.

**Uninstalling:** quit the tray app, then run `cr uninstall`. It turns autostart off, removes the install folder from your `PATH` and removes the folder a few seconds later. Your profiles, logins and settings in `%USERPROFILE%\.clauderoo` are kept.

## Quick start

A first install already set clauderoo up: your existing `~/.claude` is the home profile, named `personal`. Then:

```powershell
cr add work                  # create a second profile
cr start work                # start Claude for it in this terminal and log in once
cr default work              # optional: make plain `claude` use it in new terminals
cr tray                      # start the tray app (install already did, if you quit it)
cr autostart on              # optional: start the tray app when you log in
```

To give the home profile another name, run `cr rename personal <name>`. If clauderoo isn't set up (you installed an older version, or setup failed), run `cr init`. `--name` picks the home profile's name.

```text
> cr add work
Added profile 'work'. Run 'clauderoo start work' and sign in.
```

The first `cr start` in a folder offers to map it to the profile, then starts Claude (press Enter for yes):

```text
> cr start work
C:\src\api isn't mapped to a profile. Map it to 'work' so 'cr start' here always uses it? [Y]es / [n]o / ne[v]er
Mapped C:\src\api to work.
Starting Claude as work in C:\src\api. This can take a few seconds...
```

Once both profiles are signed in, `cr list` shows each one's account and last 5h/7d usage (`*` marks the default), and `cr usage` fetches the current numbers:

```text
> cr list
  personal  someone@example.com  12%/30%  (home)
* work      someone@example.org  42%/63%
> cr usage
personal (Max 5x)
  5h      12%  resets 15:40
  7d      30%  resets Sat 5 Dec 09:00
work (Pro)
  5h      42%  resets 15:40
  7d      63%  resets Sat 5 Dec 09:00
```

If you'd rather use the window, run `cr manage`. To open a session in a new Windows Terminal tab instead of the current one, add `--tab`.

### Only Vertex AI at work, no Claude subscription

You don't need a Claude account to use clauderoo's folders, shortcuts, conversations and launcher. With only your company's Vertex AI access:

1. Install clauderoo. A first install sets it up and opens its window: your `~/.claude` becomes the home profile, a Claude login you never sign in to.
2. Get a Vertex profile. Import the one a colleague exported (`cr import vertex.json`, or **Import profiles** on the Settings page), or make one with `cr add work` and `cr provider work vertex --project <id> --region <region>`. See [Setting up Vertex AI](docs/providers.md#setting-up-vertex-ai).
3. Sign in to Google (`gcloud auth application-default login`, or **Sign in to Google…** on the profile's Account tab) and run **Check setup** (`cr check work`).

While the home profile isn't signed in, the Vertex profile becomes your default. It's what **Start** in the tray and plain `claude` in new terminals use, and the tray stops listing the unused home profile. The main window still shows it. A default you picked yourself, or a signed-in home, is never changed.

## Limitations and non-goals

- **Windows only.** Sharing relies on NTFS junctions, keys and tokens are encrypted with Windows DPAPI, the default profile is set in your Windows user environment, and new tabs open in Windows Terminal. There are no macOS or Linux builds.
- **Not an Anthropic product.** clauderoo is an independent open-source tool and isn't affiliated with or endorsed by Anthropic. It runs the `claude` you already have installed.
- **It never writes inside `~/.claude` or `~/.claude.json`.** So `cr resume` can't copy a conversation into the home profile, and registering the MCP server is a command you run yourself.
- **Nothing goes to a cloud.** Profiles, conversations and settings stay on this PC. `cr resume` copies a conversation between local profile folders; there is no sync between machines. `cr export` moves profile settings, never logins, keys or conversations.
- **Usage is shown only for Claude-login profiles.** Vertex, API-key and Claude-token profiles have no subscription limits to show, and Claude-token profiles are never auto-switch targets. The usage endpoint isn't documented by Anthropic; if it changes, usage shows as unavailable and everything else keeps working.
- **The home profile always uses its own Claude login,** and a Claude-token profile is only signed in when clauderoo starts the session (a plain `claude` doesn't get the token).
- **Only sessions started by clauderoo are detected** when it checks for running sessions (for example before `rename` or `remove`).
- **VS Code runs one process for all its windows,** so a window can keep variables from VS Code's first start. See [Terminals, shells and editors](docs/commands.md#terminals-shells-and-editors).

## Documentation

- [Commands](docs/commands.md): every command and option, `--json` output and exit codes.
- [Providers](docs/providers.md): Claude login, Vertex AI, API keys and Claude tokens; setting up Vertex and checking a profile's sign-in.
- [Features](docs/features.md): the main window, folder launcher, usage limits, auto-switch, MCP server, doctor and shell completion.
- [How it works](docs/how-it-works.md): the folder layout, the sharing model, safety guarantees, the settings file and the log.
- [Troubleshooting](docs/troubleshooting.md): common problems and how to fix them.
- [Contributing](CONTRIBUTING.md): building, testing, project layout and code rules.
- [Changelog](CHANGELOG.md): what's in each release.

### Commands

All commands work with either `clauderoo` or `cr`, and `cr help` lists them. The full reference, grouped into profiles, sessions, terminals and editors, folders, providers, export and import, sharing and the app itself, is in [docs/commands.md](docs/commands.md).

### Providers

Each profile signs in with a Claude login (the default), Google Vertex AI, an Anthropic API key or a Claude token. See [docs/providers.md](docs/providers.md), including [Setting up Vertex AI](docs/providers.md#setting-up-vertex-ai).

### How it works

Each profile is a `CLAUDE_CONFIG_DIR` under `%USERPROFILE%\.clauderoo\profiles`. Shared folders are junctions to `~/.claude`, shared files are copied from it, and MCP servers are merged. See [docs/how-it-works.md](docs/how-it-works.md).

### Development

```powershell
dotnet build clauderoo.slnx
dotnet test  clauderoo.slnx
```

The project layout, conventions and pull request steps are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Contributing

Issues and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and send a change, and [CHANGELOG.md](CHANGELOG.md) for what's in each release.

## Security

clauderoo handles Claude login tokens, API keys and Google sign-ins. Please report vulnerabilities privately, as described in [SECURITY.md](SECURITY.md), not in a public issue.

## Support

If clauderoo saves you time, you can buy me a coffee ☕

<a href="https://buymeacoffee.com/dynamicsninja"><img src="https://img.buymeacoffee.com/button-api/?text=Buy%20me%20a%20coffee&emoji=%E2%98%95&slug=dynamicsninja&button_colour=FFDD00&font_colour=000000&font_family=Cookie&outline_colour=000000&coffee_colour=ffffff" alt="Buy me a coffee" height="40"></a>

## License

[MIT](LICENSE) © 2026 Ivan Ficko
