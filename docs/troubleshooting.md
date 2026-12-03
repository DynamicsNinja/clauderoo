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
<summary><strong>Vertex check says a model isn't available</strong></summary>

The model must be enabled in Model Garden for your project **and** served in the profile's region. Ask your admin which models and regions are enabled, or leave the model field empty to use Claude's default.
</details>
