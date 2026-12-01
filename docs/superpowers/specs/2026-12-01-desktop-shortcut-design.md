# Desktop shortcut for a profile and folder

## Intent
Start Claude Code in a chosen folder, under a chosen profile, from a desktop icon, with no typing. When you make the
shortcut you choose whether it opens a terminal or VS Code.

## Goals
- A **Desktop shortcut…** button on the profile manager's **Folders** tab, under Add folder / Remove folder.
- A small dialog with:
  - **Folder**: starts filled with the selected mapped folder, else the profile's start folder, else empty. Has a Browse… button. Any folder works, mapped or not.
  - **Opens in**: Terminal (default) or VS Code.
  - **Name**: defaults to `Claude · <profile> · <folder name>`.
  - **Create** writes `<Name>.lnk` to the user's Desktop and reports it in the tab's result line, like the other Folders actions.
- **Terminal**: opens the configured terminal and shell (`cr config`), exactly like Start session.
- **VS Code**: opens a new VS Code window on the folder with the profile's environment, the same as `cr code <profile> <dir>`.
- Double-clicking the shortcut never flashes an extra console window first.

## Non-goals
- No CLI command, no tray-menu entry, no Cursor or custom editor choice. All of these can come later.
- No list or tracking of the shortcuts that were created. They are plain `.lnk` files the user owns.
- Renaming or removing a profile does not update its shortcuts.

## Anti-goals
- A shortcut that silently starts under a different profile (for example the default profile) when its own profile is
  gone. It must say what's wrong instead.
- Overwriting an existing desktop file without asking.

## Approaches
- **A. Button and dialog (picked).** Works for any folder and puts the Terminal / VS Code choice in one place. The cost is one small extra window.
- B. Right-click a mapped folder. Only covers mapped folders and is easy to miss.
- C. Two buttons acting on the selected folder. Crowds the button column and has the same mapped-only limit as B.

The user picked A.

## Design (calls made by Claude; open to correction)
- The profile name and folder are written into the shortcut's arguments, so the shortcut doesn't depend on folder mappings.
- The shortcut targets the windowless tray exe (not `clauderoo.exe`, which is a console app), using a new launch argument pair: terminal and VS Code. Those reuse the same launch code as Start session and `cr code`.
- If the profile or folder no longer exists when the shortcut is double-clicked, it shows a message box explaining which one and does nothing else.
- Icon: the clauderoo app icon. Working directory: the chosen folder.
- If `<Name>.lnk` already exists on the Desktop, ask before replacing it. Names are cleaned of characters Windows doesn't allow in file names.
- If VS Code is chosen but `code` isn't on PATH, the dialog says so on Create, using the existing `EditorLaunch` message.
- The `.lnk` file is written through the Windows Shell link COM interface (`IShellLinkW` + `IPersistFile`), in Core so it can be tested.

## Left to the builder
- The exact argument names on the tray exe, and how the dialog is laid out (match `InputDialog` / existing dialogs).
- Tests: shortcut target, arguments, quoting of folders with spaces, name sanitising, and the missing-profile and missing-folder paths.
- A README line under Features and the Folders tab description, plus a CHANGELOG entry.
