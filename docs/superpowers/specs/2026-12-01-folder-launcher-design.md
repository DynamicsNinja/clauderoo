# Folder launcher (global hotkey)

## Intent
Get from anywhere in Windows to a Claude session in one of your mapped project folders, on that folder's profile, in a
terminal or in VS Code, with a keyboard shortcut and without hunting for a desktop icon.

## Goals
- **Hotkey.** A global hotkey, **Ctrl+Alt+C** by default and owned by the tray app, opens the launcher window "clauderoo — Open a folder". This is layout **D** from the mockups.
  - **Top:** a search box with focus on open. It filters folders by path or profile name, case-insensitive.
  - **Left pane:** **All profiles**, then each profile that has at least one mapped folder. Each shows a second line: usage (`5h 42% · 7d 63%`, from the saved usage readings, with no network call) for Claude-login profiles, otherwise the provider (`Vertex AI`, `API key`, `Claude token`).
  - **Right pane:** the mapped folders of the selected profile, or all of them. Each row shows the folder name, then `full path · profile` underneath, and "last used" on the right. Folders launched from here come first, most recent first; the rest follow alphabetically. A folder that no longer exists is shown greyed as `(missing)` and can't be launched.
  - **Bottom:** **Previous conversation** (Resume the last one / Ask / Start new), then **Terminal ↵** and **VS Code Ctrl+↵**.
- **Keyboard.**
  - Up and Down move through folders.
  - Tab moves between the search box, the profile pane and the folder list.
  - Enter opens a terminal; Ctrl+Enter opens VS Code with Claude started in its terminal.
  - Esc closes.
  - Double-click opens a terminal.
- **Launching** uses exactly the shortcut paths: `run <p> <dir> --tab --previous <m>` and `code <p> <dir> --claude --previous <m>`, run hidden. An error shows in a message box with the CLI's text. The window closes after a successful launch, and also on Esc or when it loses focus.
- **Remembered between uses:** the selected profile filter, the Previous conversation choice (default *Resume the last one*), and per-folder last-used times.
- **Tray menu:** a new **Open a folder…** item shows the hotkey, e.g. `Open a folder…   Ctrl+Alt+C`.
- **Settings:** under the tray's **Settings**, **Folder launcher hotkey…** lets you press a new combination or turn the hotkey off.
  - If Windows refuses the combination (Windows reserves it or another app owns it), the tray shows a notice: `Ctrl+Alt+C is reserved by Windows or used by another app. Choose another under Settings › Folder launcher hotkey.`
  - If the combination is AltGr+key that types a character on an installed keyboard layout (Windows treats AltGr as Ctrl+Alt), the dialog refuses it (`<combo> types "<char>" on your keyboard; choose another.`) and at startup the tray doesn't register it and says once: `<combo> types "<char>" on your keyboard. Choose another under Settings › Folder launcher hotkey.`
- **Empty state.** With no mapped folders, the list says: `No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.`
- **Look.** Light only, matching the rest of clauderoo (Windows 11 themed controls, DPI-aware). Pressing the hotkey while the launcher is already open brings it to the front.

## Non-goals
- No dark mode. That may come later as an app-wide project.
- No non-mapped folders: no recent folders, no start folders.
- No editing mappings from the launcher. The Folders tab does that.
- No CLI command for the launcher.

## Anti-goals
- A hotkey that silently fails to register.
- Stealing focus from an app the user is typing in, except when the hotkey is pressed.
- Network calls when the window opens. It must open instantly.

## Approaches
- **A. Tray-owned `RegisterHotKey` plus a WinForms window (picked, as the one sensible way).**
- B. A `.lnk` shortcut key. It is slow and limited to Start-menu or desktop shortcuts.
- C. A PowerToys plugin. It adds an external dependency.

## Design (calls made by Claude; open to correction)
- **Settings.**
  - `LauncherHotkey` in `config.json` (e.g. `"Ctrl+Alt+C"`). An empty string means off; a missing key means the default.
  - Launcher state (filter, previous mode, last-used times) goes in `~/.clauderoo/launcher.json`, written atomically, kept out of the main config so frequent writes don't touch it.
- **Hotkey plumbing.** The tray registers the hotkey on a message-only window and re-registers when the setting changes. It shows the launcher on `WM_HOTKEY`, and uses `SetForegroundWindow` with the hotkey's foreground permission.
- **Window placement.** Centred on the monitor under the mouse. Size about 640×420 logical pixels, resizable, with the size remembered.
- **Profile order** matches the profile manager's list.
- **Launch.** Reuse `ShortcutLaunch`'s hidden-CLI runner. Store last-used only after a successful launch.

## Left to the builder
- How to factor the hidden-CLI runner so the launcher and the shortcuts share it, and the exact control layout to match D.
- Tests:
  - filtering (search plus profile), ordering by last used, missing folders, the empty state;
  - the Enter and Ctrl+Enter command lines, Previous mode threading, and state persistence;
  - hotkey parsing and formatting, including round trips;
  - registration failure producing the notice;
  - the tray menu item text.
- README (Features plus a short section) and CHANGELOG `[Unreleased]`. Add a screenshot of the launcher with the `tools/Screenshots` renderer, using sample data.
