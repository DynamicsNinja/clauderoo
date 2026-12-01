# Folder Launcher Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A global hotkey (default Ctrl+Alt+C), owned by the tray, opens a light "clauderoo — Open a folder" window (layout D). It lists mapped folders filtered by profile and search, and opens one in a terminal (Enter) or in VS Code with Claude (Ctrl+Enter).

**Architecture:**
- Task 1 (Core): `LauncherState` (persisted in `~/.clauderoo/launcher.json`) and `LauncherModel`, which builds the profile pane and folder rows from config, usage readings and state, with filtering and ordering.
- Task 2 (Tray): `Hotkey` parse/format, `HotkeyListener` (`RegisterHotKey` on a message-only window), the `LauncherHotkey` config field with its setter, the Settings hotkey dialog, the tray menu item and the in-use notice.
- Task 3 (Tray): `LauncherForm` (layout D), wiring the hotkey and menu item to it, launching through the shortcut runner, docs, and a screenshot.
- Tasks 1 and 2 run in parallel; Task 3 follows.

**Tech Stack:** .NET 10, WinForms, Win32 `RegisterHotKey`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-01-folder-launcher-design.md`

## Global Constraints

- Default hotkey `Ctrl+Alt+C`. Config key `LauncherHotkey`: missing means the default, `""` means off.
- Window title `clauderoo — Open a folder`. Light only. Windows 11 themed controls, DPI-aware.
- Left pane:
  - `All profiles` (second line `<n> folders`), then each profile with at least one mapped folder, in profile-manager order;
  - second line is usage `5h <p>% · 7d <p>%` (rounded) for Claude-login profiles with a saved reading; otherwise `Vertex AI` / `API key` / `Claude token`, or `Claude login` when there's no reading.
- Rows show the folder name (last path segment, or the drive for a root), then `<full path> · <profile>`, then a last-used label on the right: `just now` / `N minutes ago` / `N hours ago` / `yesterday` / `N days ago`, or empty if never used.
- **Order:** launched folders by last-used descending, then the rest by path (ordinal, case-insensitive).
- **Search:** case-insensitive substring over the full path and the profile name.
- **Missing folder:** greyed, with label `(missing)`, and can't be launched.
- **Empty state:** `No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.`
- **In-use notice:** `<hotkey> is already used by another app. Choose another under Settings › Folder launcher hotkey.`
- **Tray menu item:** `Open a folder…`, with the hotkey shown as the shortcut text.
- **Launch:**
  - Terminal: `run <p> <dir> --tab --previous <m>`
  - VS Code: `code <p> <dir> --claude --previous <m>`
  - Both run through the existing hidden-CLI runner. Last-used is recorded only after success.
- Previous mode default is `last`. State remembered: filter (`null` = All), previous mode, last-used per folder (normalized path → UTC time), window size.

## Review Focus

1. A corrupt or partial `launcher.json` → defaults, with no crash when the hotkey is pressed → test in Task 1.
2. A mapping whose profile was removed or renamed → that row doesn't appear, and nothing crashes → test in Task 1.
3. `RegisterHotKey` failing (combination in use) → notice shown once, and the launcher is still reachable from the tray menu → test in Task 2.
4. Changing the hotkey while the tray runs → the old one is unregistered and the new one registered, with no leak → test in Task 2.
5. Enter on a `(missing)` row does nothing and says why → test in Task 3.

---

### Task 1: `LauncherState` and `LauncherModel` in Core (parallel with Task 2)

**Files:**
- Create: `src/Clauderoo.Core/LauncherState.cs`, `src/Clauderoo.Core/LauncherModel.cs`
- Modify: `src/Clauderoo.Core/ClauderooPaths.cs` (add `LauncherFile => Path.Combine(Root, "launcher.json")`)
- Test: `tests/Clauderoo.Core.Tests/LauncherModelTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class LauncherState { string? Filter; string Previous = "last"; Dictionary<string, DateTimeOffset> LastUsed (keys are normalized folder paths, case-insensitive); int? Width; int? Height; }`
    - `public static LauncherState Load(ClauderooPaths p)`: returns defaults on missing, corrupt or partial files
    - `public void Save(ClauderooPaths p)`: atomic, via `AtomicFile`
  - `public record LauncherProfile(string? Name, string Title, string Detail)`: Name null means All profiles
  - `public record LauncherRow(string Dir, string Profile, string Name, string Detail, string LastUsedLabel, bool Missing)`
  - `public static class LauncherModel`:
    - `IReadOnlyList<LauncherProfile> Profiles(ClauderooConfig cfg, IReadOnlyDictionary<string, UsageReading> usage)`
    - `IReadOnlyList<LauncherRow> Rows(ClauderooConfig cfg, LauncherState state, string? profile, string search, DateTimeOffset now, Func<string, bool> dirExists)`
    - `string Ago(DateTimeOffset when, DateTimeOffset now)`: the last-used label rules
  - Profile order comes from `cfg.Profiles` (the order the profile manager uses; check how ProfilesForm orders, and match it).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Profiles_AllFirst_ThenOnlyProfilesWithFolders()    // 3 profiles, 2 with folders → ["All profiles", p1, p2]; All detail "3 folders"
[Fact] public void Profiles_Detail_UsageOrProvider()                  // login+reading → "5h 42% · 7d 63%"; login no reading → "Claude login"; vertex → "Vertex AI"; apikey → "API key"; token → "Claude token"
[Fact] public void Rows_FilterByProfile_AndSearch()                   // profile "work" + search "BILL" → only C:\src\company\billing
[Fact] public void Rows_SearchMatchesProfileName()                    // search "perso" → personal's folders
[Fact] public void Rows_Order_LastUsedThenPath()                      // one used 1h ago, one used yesterday, two unused → used (newest first), then unused by path
[Fact] public void Rows_MissingFolder_Flagged()                       // dirExists false → Missing true, LastUsedLabel "(missing)"
[Fact] public void Rows_UnknownProfileMapping_Skipped()               // Folders maps a dir to "gone" → no row
[Fact] public void Rows_NameIsLastSegment_DriveForRoot()              // C:\src\api → "api"; D:\ → "D:"
[Theory, InlineData(20,"just now"), InlineData(300,"5 minutes ago"), InlineData(7200,"2 hours ago"), InlineData(30*3600,"yesterday"), InlineData(3*86400,"3 days ago")]
public void Ago_Labels(int seconds, string expected)
[Fact] public void State_RoundTrip()                                  // Save then Load equals (Filter, Previous, LastUsed, Width, Height)
[Theory, InlineData(""), InlineData("{"), InlineData("[]"), InlineData("{\"Previous\":\"bogus\"}")]
public void State_Corrupt_GivesDefaults(string text)                  // Previous "last", Filter null, empty LastUsed
```

- [ ] **Step 2: Run them to verify they fail.** Run `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~LauncherModelTests`.
- [ ] **Step 3: Implement.** Validate `Previous` with `PreviousConversation.TryParse`, and fall back to `last` when it's invalid.
- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.
- [ ] **Step 5: Commit** `feat: launcher model and remembered state`

### Task 2: Hotkey plumbing in the tray (parallel with Task 1)

**Files:**
- Create: `src/Clauderoo.Tray/Hotkey.cs`, `src/Clauderoo.Tray/HotkeyListener.cs`, `src/Clauderoo.Tray/HotkeyDialog.cs`
- Modify: `src/Clauderoo.Core/ClauderooConfig.cs` (`[JsonIgnore(WhenWritingNull)] public string? LauncherHotkey`); `ProfileManager` gets `SetLauncherHotkey(string? value)` through `ConfigStore.Update`; `src/Clauderoo.Tray/TrayMenu.cs` / `TrayContext.cs` / `TrayText.cs` get the menu item, the Settings item and the notice.
- Test: `tests/Clauderoo.Core.Tests/HotkeyTests.cs`

**Interfaces:**
- Produces:
  - `internal readonly record struct Hotkey(Keys Key, bool Ctrl, bool Alt, bool Shift, bool Win)` with:
    - `static bool TryParse(string? s, out Hotkey h)`: case-insensitive, tokens joined by `+` with optional spaces, modifiers in any order; at least one modifier and exactly one non-modifier key
    - `override string ToString()`: canonical `Ctrl+Alt+Shift+Win+<Key>` order
    - `const string Default = "Ctrl+Alt+C"`
    - `static Hotkey? FromConfig(string? configValue)`: missing → Default, `""` → null (off), invalid → Default
  - `internal sealed class HotkeyListener : IDisposable` with `bool Register(Hotkey h)` (false when Windows refuses), `void Unregister()`, and `event Action? Pressed`. It wraps a `NativeWindow` (message-only, `HWND_MESSAGE`) that handles `WM_HOTKEY` (0x0312). Re-registering unregisters first. Make registration injectable (`Func<IntPtr,int,uint,uint,bool>` register / unregister) for tests.
  - `internal sealed class HotkeyDialog : Form`: a "Press a new shortcut" box that captures `KeyDown` into a `Hotkey`, plus **Turn off** and **Default** buttons. `ResultValue` is a string: the canonical hotkey, `""` for off, or null when cancelled.
  - TrayContext:
    - on start, `FromConfig` → `Register`. On failure, show the notice once per startup or change, via the existing notice or balloon mechanism.
    - the **Open a folder…** menu item has `ShortcutKeyDisplayString` = the hotkey (or none when it's off) and calls `Action openLauncher` (a stub until Task 3 wires `LauncherForm`). `Pressed` calls the same action.
    - under Settings, **Folder launcher hotkey…** opens the dialog, saves through `SetLauncherHotkey`, and re-registers.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory, InlineData("Ctrl+Alt+C"), InlineData("ctrl + alt + c"), InlineData("Alt+Ctrl+C"), InlineData("Ctrl+Shift+F12"), InlineData("Win+Alt+K")]
public void TryParse_Valid_RoundTripsCanonical(string s)   // ToString() canonical: "Ctrl+Alt+C", "Ctrl+Alt+C", "Ctrl+Alt+C", "Ctrl+Shift+F12", "Alt+Win+K"? → use canonical order Ctrl,Alt,Shift,Win: "Alt+Win+K"
[Theory, InlineData("C"), InlineData("Ctrl+Alt"), InlineData("Ctrl+Alt+C+D"), InlineData("Ctrl+Bogus"), InlineData("")]
public void TryParse_Invalid(string s)
[Fact] public void FromConfig_MissingDefault_EmptyOff_InvalidDefault()
[Fact] public void Listener_RegisterFails_ReturnsFalse()        // injected register returns false
[Fact] public void Listener_Reregister_UnregistersOld()         // fake records calls: Register(A), Register(B) → unregister(A) before register(B); Dispose → unregister(B)
[Fact] public void Listener_WmHotkey_RaisesPressed()            // simulate WndProc message 0x0312 with the registered id → Pressed fired once
[Fact] public void Menu_OpenAFolder_ShowsHotkey()               // tray menu built with hotkey "Ctrl+Alt+C" → item text "Open a folder…", ShortcutKeyDisplayString "Ctrl+Alt+C"; off → empty
[Fact] public void InUseNotice_Text()                           // TrayText notice == "Ctrl+Alt+C is already used by another app. Choose another under Settings › Folder launcher hotkey."
[Fact] public void SetLauncherHotkey_Persists()                 // ProfileManager.SetLauncherHotkey("") → config LauncherHotkey == ""; null → removed
```

Fix the first theory so it expects explicit canonical strings: `["Ctrl+Alt+C", "Ctrl+Alt+C", "Ctrl+Alt+C", "Ctrl+Shift+F12", "Alt+Win+K"]`.

- [ ] **Step 2: Run them to verify they fail.**
- [ ] **Step 3: Implement.** Follow the existing tray menu, notice and Settings patterns (TrayMenu.cs, TrayText.cs, TrayContext.cs). Don't touch README or CHANGELOG.
- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.
- [ ] **Step 5: Commit** `feat: global hotkey for the folder launcher`

### Task 3: `LauncherForm` and wiring (after Tasks 1 and 2)

**Files:**
- Create: `src/Clauderoo.Tray/LauncherForm.cs`
- Modify: `src/Clauderoo.Tray/TrayContext.cs` (`openLauncher` shows a single instance; pressing again brings it to the front), `src/Clauderoo.Tray/ShortcutLaunch.cs` (expose the runner for reuse if needed), `tools/Screenshots/` (add `launcher.png`), `README.md`, `CHANGELOG.md`
- Test: `tests/Clauderoo.Core.Tests/LauncherFormTests.cs`

**Interfaces:**
- Consumes: Task 1's `LauncherState`, `LauncherModel`, `LauncherProfile`, `LauncherRow`; Task 2's `Hotkey` and the `openLauncher` hook.
- Produces: `internal LauncherForm(ClauderooConfig cfg, ClauderooPaths paths, IReadOnlyDictionary<string, UsageReading> usage, Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Func<DateTimeOffset> now, Func<string, bool> dirExists)`.
  - Test hooks:
    - `ProfilesForTest`, `RowsForTest` (each "name | detail | label");
    - `internal string? FilterForTest { get; set; }`, `SearchForTest`, `SelectRowForTest(int)`;
    - `internal string PreviousForTest { get; set; }`;
    - `internal void EnterForTest(bool ctrl)`;
    - `internal string? LastCliForTest`, `internal string StatusForTest`.

Layout follows D: search on top; left list of profiles (two-line owner-drawn items); right list of folders (two-line owner-drawn rows with the last-used label on the right, missing ones greyed); bottom row with the Previous dropdown (`Resume the last one` / `Ask` / `Start new`), `Terminal ↵` (default button) and `VS Code Ctrl+↵`. Behaviour:
- **Keyboard:** Up and Down move folders even while the search box has focus; Tab cycles; Esc closes.
- **Closing:** it closes on deactivate and after a successful launch. Size is restored from and saved to the state.
- **Position:** centred on the monitor under the cursor.
- **Missing row:** Enter shows `This folder no longer exists.` in the status line and doesn't launch.
- **CLI failure:** a message box with the CLI's error. On success, `LastUsed[dir] = now` and the state is saved.
- **Empty state:** shows the Global Constraints text.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Opens_WithRememberedFilterAndPrevious()     // state Filter "work", Previous "ask" → FilterForTest "work", PreviousForTest "ask"
[Fact] public void Search_FiltersRows()
[Fact] public void Enter_LaunchesTerminal()                    // LastCliForTest == "run work C:\…\billing --tab --previous last"
[Fact] public void CtrlEnter_LaunchesVsCode()                  // "code work … --claude --previous last"
[Fact] public void Success_RecordsLastUsed_AndSavesState()
[Fact] public void Failure_DoesNotRecordLastUsed()             // runCli → (1,"Unknown profile …")
[Fact] public void MissingRow_DoesNotLaunch()                  // StatusForTest == "This folder no longer exists."
[Fact] public void EmptyState_ShowsHint()
```

- [ ] **Step 2: Run them to verify they fail.**
- [ ] **Step 3: Implement,** and wire TrayContext's `openLauncher` to the form.
- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.
- [ ] **Step 5: Screenshot.**
  - Add `launcher.png` to `tools/Screenshots`, with sample data: All profiles selected, search empty, the first row selected, and a few last-used labels.
  - Render it, then open the PNG and check it uses themed controls and only sample data.
  - Never run the renderer against the real home.
- [ ] **Step 6: Docs**
  - README Features: add "**Folder launcher.** Press Ctrl+Alt+C anywhere to pick a mapped folder (filter by profile, type to search) and open it in a terminal (Enter) or VS Code (Ctrl+Enter)."
  - README: a short "Folder launcher" section after Folders, with the keys, the hotkey setting and the image.
  - CHANGELOG `[Unreleased]` › `### Added`: the same sentence.
- [ ] **Step 7: Commit** `feat: folder launcher window (Ctrl+Alt+C)`
