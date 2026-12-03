# Modern UI for the tray app and profile manager

## Intent
The user says the tray app "looks like a bit old app" and wants it to look like the apps people use today. After
seeing three directions, they picked two and approved the full mockups of both:
- **A · Windows 11**: light, Fluent, like Settings or Dev Home.
- **C · Dark**: a developer-tool look.

Mockups: `.superpowers/brainstorm/20423-1796222960/content/all-screens.html`. That folder is git-ignored; copy the
file next to this spec, at `docs/superpowers/specs/2026-12-02-modern-ui-mockups.html`, and treat it as the visual
reference.

The user picked **WPF with the WPF-UI library, screen by screen, in parallel where possible**, on its own branch
(`feat/modern-ui`).

## What "done" looks like
- Every window clauderoo shows (the tray, profile manager, dialogs and launcher) uses the new look.
- There is one theme setting: **System** (the default, following Windows' app mode), **Light** (A) or **Dark** (C).
- The tray icon behaves like the popular tray apps:
  - a **left click** opens a flyout of profile tiles;
  - a **right click** opens a short menu.
- Nothing the app does today is lost. The command line is untouched.

## Goals
1. **Theme.** Light = A, dark = C, with token values taken from the mockup's `.ta` and `.tc` CSS variables (backgrounds, surfaces, borders, text, sub-text, accent, track, ok/warn/bad, radius).
   - Light uses the Windows blue accent `#0067c0`. Following the user's own Windows accent is a nice-to-have.
   - Dark uses the clauderoo orange `#d9734a`.
   - Dark shows numbers and paths in Cascadia Mono, falling back to Consolas.
   - Switching theme applies to open windows without a restart.
2. **Window materials:** Mica on main windows and Acrylic on the tray flyout and launcher, where Windows supports them. Fall back to plain theme colours on Windows 10 or when transparency effects are off.
3. **Tray.**
   - **Left click** opens a flyout anchored above the tray (mockup "Tray"), **instantly** (the user's decision). Double-click-to-start-default goes away, and the tooltip and docs that mention it are updated. The flyout has:
     - a status line;
     - one tile per profile: avatar or colour, name, a default badge, provider or account line, mini usage bars, `⋯` and a Start button;
     - footer buttons for Folders (with its hotkey), Conversations and Manage.
   - The flyout starts with a search box **in both themes** (Claude's call: keyboard behaviour must not depend on the theme; the mockup only showed it in C). Typing filters the profiles and folders, and Enter starts the top match.
   - **Problem and setup states** (Claude's call): a left click still opens the flyout. In place of the tiles, or above them, it shows a status banner with the same actions the menu offers today in that state: Set up clauderoo, Retry, Recent messages, Copy details, Show the settings file. With no usable profiles, the flyout shows the setup card.
   - **Right click** opens a short menu: Start default, Start isolated, Open a folder, Continue a conversation, Manage profiles, New profile, Refresh usage, Exit. Problem and setup states keep their existing items.
   - The `⋯` on a tile opens that profile's menu: Start, Start isolated, Start in folder, Open in VS Code, Set as default, Profile settings.
   - Every action available today from the tray stays reachable from the flyout, the right-click menu or the Settings page.
4. **Profile manager** becomes **one window with a sidebar** (mockups "Profile manager" to "Settings").
   - The **Profiles** section lists each profile with its avatar, sub-line and running dot.
   - The **App** section has pages for **Folders & launcher**, **Conversations**, **Auto-switch** and **Settings**.
   - There's **New profile** at the bottom, on Ctrl+N.
   - The profile page has a header with the avatar, name, labels, the Default button and the **Start session** button.
   - Usage shows as bars in A and stat tiles in C.
   - The tabs are Account, Folders, Environment and Sharing, with the same content and rules as today.
   - A **Ctrl+K command bar** sits in the title bar **in both themes** (Claude's call, for the same reason). It searches profiles, folders and actions.
5. **Pages that replace separate windows:**
   - **Conversations** replaces ConversationsForm.
   - **Auto-switch** replaces AutoSwitchDialog: an on/off switch, the threshold, an ordered list with toggles and drag or move buttons, and the last switch.
   - **Settings** replaces the tray's Settings submenu: theme, launcher hotkey, start at sign-in, the terminal and shell new sessions open in, update checks and Check now, Check this PC, Open profiles folder, version and About, and Import and Export.
   - The old windows stay reachable by the same entry points: the tray item "Continue a conversation…" opens the main window on that page.
6. **Dialogs, restyled with the same layout and fields as today:**
   - New profile: name, four sign-in choices, colour.
   - Desktop shortcut.
   - Import from a link.
   - Hotkey.
   - Sharing and the exclusion picker.
   - Removed profiles.
   - Use from Claude.
   - Input.
   - Update.
   - Problems / recent messages.
   - Doctor (Check this PC).
   - The folder launcher (mockup "Launcher") as a borderless palette.
   - Message boxes use WPF-UI's message box in the theme.
7. **Keyboard and accessibility stay at least as good as today:**
   - every access key and shortcut;
   - Enter and Esc;
   - tab order;
   - screen-reader names;
   - DPI scaling up to 200%;
   - high contrast, which falls back to the system colours.
8. **Screenshots:** `tools/Screenshots` renders the new windows, light and dark, from sample data only. The README and docs images are refreshed at the end.

## Non-goals
- New features shown in the mockups that don't exist today. They're mock-up dressing, not scope:
  - a "Shortcuts" tab;
  - "Sign out";
  - "Use in auto-switch" on the Account tab;
  - "Paste .env";
  - drag-to-reorder, unless it's cheap; move up and down is enough;
  - Windows usage notifications;
  - "last switch" text, unless the data already exists;
  - folder "Last used", unless the data already exists.
- Any change to Core logic, the CLI or behaviour. The one allowed config change is the theme setting (below).
- Windows 10-only polish. It must work there, but it needn't look identical.
- WinUI 3, WebView2 and a self-contained runtime.

## Anti-goals
- **A step that leaves the branch broken.** The whole redesign ships at once (the user's decision): it's built on `feat/modern-ui` and merged and released once at the end. Each step must still leave the branch building and its tests green, so steps can be reviewed one at a time.
- **Losing behaviour while moving a screen:** validation, the write gate, guards, confirmations, the dirty-state prompt (ConfirmLeave), refresh after changes, or masked and secret handling. Each moved screen keeps the existing tests' assertions, ported.
- **A noticeably slower start or a much bigger download.** Measure clauderoow's start time and the zip size before and after. It needs a reason if start time grows by more than 30% or the zip by more than 5 MB.
- **Hard-coded colours** outside the theme dictionaries.

## Constraints
- .NET 10, `net10.0-windows`, framework-dependent single-file publish (`-p:PublishSingleFile=true --self-contained false`), as `release.yml` and the README do today. Same zip, the same three exes, the same `install` and `upgrade` paths.
- WPF-UI 4.1 or later (that's when .NET 10 support arrived). Pin the exact version. WPF-UI.Tray isn't needed (see Design).
- Tests use xUnit, in `tests/Clauderoo.Core.Tests`, which runs on CI's Windows runner. WPF UI tests need an STA thread, using the same pattern as the existing WinForms test collection.

## Approaches
- **A. Restyle WinForms in place.** It keeps everything, but needs many hand-drawn controls, the flyout is hard, and the result looks "almost native". Not picked.
- **B. WPF + WPF-UI, screen by screen (picked by the user).** Ready-made Fluent controls, themes, Mica and Acrylic, and precedent in EarTrumpet and FluentFlyout. It costs a rewrite of the UI layer, done incrementally.
- **C. WinUI 3.** The most native look, but it adds the Windows App SDK runtime or a large download, has no built-in tray icon, and its screens are hard to test. Not picked.
- **D. WebView2 with HTML.** Matches the mockups exactly, but doesn't feel native, uses more memory and adds a runtime. Not picked.

## Design (Claude's calls, open to correction)
- **One process, both frameworks.**
  - The Tray project sets `UseWPF` alongside `UseWindowsForms`.
  - The WinForms `ApplicationContext`, `NotifyIcon`, hotkey listener and message loop stay as they are.
  - A WPF `Application` object is created once, on the same STA thread, with `ShutdownMode=OnExplicitShutdown`. It holds the theme dictionaries.
  - New windows are WPF `Window`s (WPF-UI `FluentWindow`). They're shown from WinForms code, with `ElementHost.EnableModelessKeyboardInterop` for modeless ones.
  - This lets old and new windows coexist while screens move one by one.
- **The tray icon stays the WinForms `NotifyIcon`.** It works today and needs no new dependency.
  - A left click shows the WPF flyout, positioned from the tray icon's rectangle (`Shell_NotifyIconGetRect`) and the taskbar edge. It's dismissed on deactivate or Esc.
  - A right click shows the short menu. It's a themed WPF `ContextMenu`, or the existing `ContextMenuStrip` restyled if that proves simpler and looks right in both themes.
- **Theme service** (Tray project): `AppTheme { System, Light, Dark }`.
  - It's stored as an optional field in Core's `ClauderooConfig`, next to `LauncherHotkey` and written the same way (Claude's call). A missing value means System, and older versions ignore the field. `cr config` doesn't show or set it, so the CLI stays untouched.
  - It watches Windows' app mode and swaps the WPF-UI theme and our token dictionary (`Light.xaml`, `Dark.xaml`, with token keys named after the mockup CSS variables).
  - WinForms windows that haven't moved yet keep their current look. Mixed looks during the migration are acceptable.
- **Models and windows.** The existing logic in the forms (guards, write gate, validation, `TrayText` strings) moves into small UI-free model classes where it isn't already in one (as `LauncherModel` and `CheckProgressModel` are). WPF windows bind to those models.
  - Tests exercise the models directly, plus a thin set of window tests: it builds, the key controls are present, tab order and access keys are right, and the theme resources resolve in both themes.
  - Plain code-behind or small view-models are fine. No MVVM framework dependency.
- **Moving each screen:** build the WPF version, switch its entry points to it, port its tests, then delete the WinForms version in the same step. The app never shows two versions of one screen.
- **Order and parallelism.** Each step leaves the branch building and its tests green.
  1. **Foundation (serial, first).**
     - Add WPF and WPF-UI, the theme service, both token dictionaries and the shared styles (card, row, toggle row, tile, stat tile, segmented control, mono text).
     - Set up the WPF test pattern and teach the Screenshots tool to render a WPF window.
     - Add the Theme setting in the existing tray Settings submenu, for now.
     - **Gate before step 2:** single-file publish works, start time and zip size are measured, and one trivial window renders in both themes on CI.
  2. **Standalone windows, in parallel:**
     - the tray flyout plus the short right-click menu;
     - the folder launcher;
     - New profile;
     - Desktop shortcut;
     - Import from a link;
     - the small dialogs (Hotkey, Input, Use from Claude, Removed profiles, Update, Problems, Doctor, Sharing with the exclusion picker).
     These touch different files. Each one is an independent task, and only shared styles may need a follow-up.
  3. **Main window shell (serial):** sidebar, header, page navigation, the Ctrl+K bar, and the Account tab for a Claude-login profile. The other tabs and pages are placeholders until step 4. There's no release in between, so no bridge to the old ProfilesForm is needed. ProfilesForm stays the live window until step 4 finishes, and then the entry points switch over.
  4. **Pages and tabs, in parallel, all inside the shell:** the Account tab for the other providers (Vertex with Check setup, API key, token), the Folders, Environment and Sharing tabs, and the Conversations, Auto-switch and Settings pages. The Settings page then replaces the tray's Settings submenu.
  5. **Finish:** delete the remaining WinForms windows, refresh the screenshots and docs, update the CHANGELOG, and measure start time and zip size against the gate. Then open one PR from `feat/modern-ui`, and merge and release only when the user says so.

## Left to the builder
- The exact WPF-UI controls for each mockup element, and the flyout animation.
- How the dark theme shows Ctrl+K results. It should reuse the launcher's matching (LauncherModel) and the tray actions.
- Whether the right-click menu is WPF or a restyled ContextMenuStrip. Decide after the foundation step, by how it looks in both themes.
- The test details. Every existing assertion about behaviour must survive in a model test or a window test.
