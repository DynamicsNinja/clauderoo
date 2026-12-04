# Troubleshooting

Fixes for the problems people run into most often.

[← Back to README](../README.md)

If none of these match, run `cr doctor` first (see [Doctor](features.md#doctor)) and check the [log file](how-it-works.md#log-file) with `cr logs`.

<details>
<summary><strong>Plugins installed from a non-home profile</strong></summary>

If you install or update a plugin from a non-home profile, that profile's folder path is recorded in the shared plugin records (`plugins\installed_plugins.json`, `plugins\known_marketplaces.json`). It's best to manage plugins from the home profile.

`cr remove` refuses to remove a profile whose folder is referenced there. Reinstall those plugins from home, or use `cr remove <name> --force`.
</details>

<details>
<summary><strong>Cleaning up removed profiles</strong></summary>

Removed profiles are moved to `%USERPROFILE%\.clauderoo\profiles\_removed\<name>-<timestamp>`, never deleted, and their shared-folder junctions are unlinked first.

To clean them up, use `cr removed` to see what's there and `cr purge` to delete copies permanently (for example `cr purge --older-than 30d`), or **Restore removed profiles…** on the main window's Settings page. Both remove junctions as links and never touch what they point to.

If you delete folders in `_removed` by hand instead, use Explorer or `rd /s`. **Don't** use PowerShell 5.1 `Remove-Item -Recurse` on these folders: it can follow junctions into the shared folders. To remove all of clauderoo's data when uninstalling, use `cr uninstall --purge`, which never follows junctions.
</details>

<details>
<summary><strong>Something isn't working and you don't know why</strong></summary>

Run `cr doctor` (or **Check this PC…** on the main window's Settings page). It checks Claude Code, `PATH`, the MCP server, the default profile and every profile's shared-folder links, and says how to fix what it finds.
</details>

<details>
<summary><strong><code>cr</code> is not recognized after installing</strong></summary>

Open a new terminal. Terminals that were already open keep the old `PATH`. If it still isn't found, check that `%LOCALAPPDATA%\clauderoo` is in your user `PATH`.
</details>

<details>
<summary><strong>"'claude' was not found on PATH" or "Claude Code isn't installed"</strong></summary>

Claude Code isn't installed, or clauderoo can't see it yet:

- **Not installed:** the tray app offers to install it with Anthropic's installer. You can also run `irm https://claude.ai/install.ps1 | iex` in PowerShell yourself. Other ways are in [Anthropic's setup guide](https://code.claude.com/docs/en/setup).
- **Installed, but clauderoo can't find it:** before 1.3.0, the tray app kept the `PATH` it started with and missed a Claude Code installed later. Update clauderoo (`cr upgrade`), or exit the tray app and start it again.
- **Still not found:** check that `claude` works in a *new* terminal, and that the folder it's in (usually `%USERPROFILE%\.local\bin`) is in your user `PATH`.
</details>

<details>
<summary><strong>Windows warns about install.cmd</strong></summary>

`install.cmd` came from the internet, so Windows may show a security warning or a SmartScreen prompt ("Windows protected your PC") before running it. It isn't code-signed. Choose **Run**, or **More info › Run anyway**. To check the download first, compare the zip's SHA256 with the `.sha256` file on the release page: `Get-FileHash clauderoo-<version>-win-x64.zip`.
</details>

<details>
<summary><strong>Vertex check says a model isn't available</strong></summary>

The model must be enabled in Model Garden for your project **and** served in the profile's region. Ask your admin which models and regions are enabled, or leave the model field empty to use Claude's default.
</details>
