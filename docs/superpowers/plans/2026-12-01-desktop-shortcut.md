# Desktop Shortcut Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A **Desktop shortcut…** button on the profile manager's Folders tab that writes a `.lnk` to the Desktop. The shortcut starts Claude in a chosen folder under the profile, in the configured terminal or in VS Code.

**Architecture:** Core gets a `DesktopShortcut` class that builds the shortcut's name, arguments and path, and writes or reads `.lnk` files through `IShellLinkW`. The `.lnk` points at the windowless tray exe (`clauderoow.exe`) with `--launch terminal|code <profile> <dir>`. The tray handles `--launch` before its single-instance mutex. It runs the CLI hidden (`clauderoo run <p> <dir> --tab` or `clauderoo code <p> <dir>`) and shows the CLI's error in a message box when it exits non-zero. A new `ShortcutDialog` in the tray collects folder, kind and name.

**Tech Stack:** .NET 10, WinForms, xUnit, COM interop (`IShellLinkW` / `IPersistFile`).

**Spec:** `docs/superpowers/specs/2026-12-01-desktop-shortcut-design.md`

## Global Constraints

- Default name: `Claude · <profile> · <folder name>`; file is `<Name>.lnk` on `Environment.SpecialFolder.DesktopDirectory`.
- Terminal = configured terminal and shell, exactly like Start session; VS Code = same as `cr code <profile> <dir>`.
- No console window flashes on double-click: the `.lnk` target is `clauderoow.exe`, resolved with `AutoStart.ResolveExe(localAppData, <tray exe next to running assembly>)`.
- A missing profile or folder shows a message box and starts nothing; never falls back to another profile.
- Never overwrite an existing `.lnk` without asking.
- Icon: the clauderoo app icon (the target exe's icon, index 0). Working directory: the chosen folder.
- No CLI command, no tray-menu entry, no Cursor option, no shortcut tracking.

## Review Focus

1. A drive-root folder like `C:\` keeps its trailing backslash when quoted (`"C:\\"` must not swallow the closing quote) → test in Task 1.
2. Folder and profile names with spaces, `&`, or non-ASCII (`·`) survive the round trip into the `.lnk` and back → test in Task 1.
3. A name made only of invalid file-name characters or dots (`"..."`, `"<>"`) still gives a valid file name → test in Task 1.
4. A root folder's default name uses something readable (`C`), not an empty string → test in Task 1.
5. Opening the dialog with no mapped folder selected and no start folder: Create stays disabled until a folder is chosen → test in Task 3.

---

### Task 1: `DesktopShortcut` in Core

**Files:**
- Create: `src/Clauderoo.Core/DesktopShortcut.cs`
- Test: `tests/Clauderoo.Core.Tests/DesktopShortcutTests.cs`

**Interfaces:**
- Produces:
  - `public enum ShortcutKind { Terminal, VsCode }`
  - `public sealed record ShortcutInfo(string Target, string Arguments, string WorkingDir, string IconPath, int IconIndex)`
  - `public static class DesktopShortcut` with:
    - `public const string LaunchArgument = "--launch";`
    - `public static string KindArgument(ShortcutKind k)`: `"terminal"` or `"code"`
    - `public static bool TryParseKind(string s, out ShortcutKind k)` (case-insensitive)
    - `public static IReadOnlyList<string> Arguments(ShortcutKind kind, string profile, string dir)`: `["--launch", kind, profile, dir]`
    - `public static string DefaultName(string profile, string dir)`
    - `public static string SafeFileName(string name)`
    - `public static string PathFor(string desktopDir, string name)`: `Path.Combine(desktopDir, SafeFileName(name) + ".lnk")`
    - `public static string TrayExe()`: `AutoStart.ResolveExe(LocalAppData, Path.Combine(AppContext.BaseDirectory, "clauderoow.exe"))`
    - `public static void Write(string lnkPath, ShortcutKind kind, string profile, string dir, string trayExe)`: creates the directory if missing; target = `trayExe`, arguments = `Launcher.WindowsCommandLine(Arguments(...))`, working dir = `dir`, icon = `(trayExe, 0)`, description = `"Start Claude as <profile> in <dir>"`
    - `public static ShortcutInfo Read(string lnkPath)`

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Arguments_Terminal() =>
    Assert.Equal(["--launch", "terminal", "work", @"C:\src\app"], DesktopShortcut.Arguments(ShortcutKind.Terminal, "work", @"C:\src\app"));
[Fact] public void Arguments_VsCode() =>
    Assert.Equal("code", DesktopShortcut.Arguments(ShortcutKind.VsCode, "work", @"C:\x")[1]);
[Theory, InlineData("terminal", ShortcutKind.Terminal), InlineData("CODE", ShortcutKind.VsCode)]
public void TryParseKind_Known(string s, ShortcutKind k) { Assert.True(DesktopShortcut.TryParseKind(s, out var got)); Assert.Equal(k, got); }
[Fact] public void TryParseKind_Unknown() => Assert.False(DesktopShortcut.TryParseKind("cursor", out _));
[Fact] public void DefaultName_UsesFolderName() =>
    Assert.Equal("Claude · work · app", DesktopShortcut.DefaultName("work", @"C:\src\app\"));
[Fact] public void DefaultName_DriveRoot() =>
    Assert.Equal("Claude · work · C", DesktopShortcut.DefaultName("work", @"C:\"));
[Theory, InlineData("a<b>c", "a_b_c"), InlineData("  x.  ", "x"), InlineData("...", "Claude"), InlineData("<>", "__")]
public void SafeFileName_Cleans(string input, string expected) => Assert.Equal(expected, DesktopShortcut.SafeFileName(input));
[Fact] public void PathFor_AddsLnk() =>
    Assert.Equal(@"D:\Desk\Claude · w · a.lnk", DesktopShortcut.PathFor(@"D:\Desk", "Claude · w · a"));

// Round trip through a real .lnk (temp dir): spaces, &, ·, and a drive root.
[Theory, InlineData(@"C:\My Projects\a&b · c"), InlineData(@"C:\")]
public void Write_Read_RoundTrip(string dir)
{
    // write to a temp folder with trayExe = a temp file path; read back
    // Assert: Target == trayExe; IconPath == trayExe; IconIndex == 0; WorkingDir == dir;
    // CommandLineToArgv-style split of Arguments (use the existing parser the Launcher tests use, or Environment-free split helper in the test)
    //   equals ["--launch", "terminal", "my profile", dir]
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~DesktopShortcutTests`
Expected: compile failure, `DesktopShortcut` not defined.

- [ ] **Step 3: Implement `DesktopShortcut`**

- `DefaultName`: `Path.GetFileName(Path.TrimEndingDirectorySeparator(dir))`. If that's empty (a drive root), use `dir.TrimEnd('\\', '/', ':')`.
- `SafeFileName`: replace each `Path.GetInvalidFileNameChars()` char with `_`, then trim spaces and dots. If the result is empty, return `"Claude"`.
- COM: declare `[ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(InterfaceIsIUnknown)] IShellLinkW` with the full vtable order. Create it from CLSID `00021401-0000-0000-C000-000000000046` (`Type.GetTypeFromCLSID` + `Activator.CreateInstance`) and cast to `System.Runtime.InteropServices.ComTypes.IPersistFile` for `Save` and `Load`. Release with `Marshal.FinalReleaseComObject`.
- Turn a COM failure into `ClauderooException("Couldn't create the shortcut: <message>")`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~DesktopShortcutTests`
Expected: all PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Clauderoo.Core/DesktopShortcut.cs tests/Clauderoo.Core.Tests/DesktopShortcutTests.cs
git commit -m "feat: write desktop shortcuts that launch a profile in a folder"
```

### Task 2: `--launch` in the tray exe

**Files:**
- Create: `src/Clauderoo.Tray/ShortcutLaunch.cs`
- Modify: `src/Clauderoo.Tray/Program.cs` (handle `--launch` right after the `--auto-once` check, before the mutex)
- Test: `tests/Clauderoo.Core.Tests/ShortcutLaunchTests.cs`

**Interfaces:**
- Consumes: `DesktopShortcut.LaunchArgument`, `TryParseKind`, `KindArgument`.
- Produces: `internal static class ShortcutLaunch` with:
  - `internal static IReadOnlyList<string>? CliArgs(string[] args)`: for `["--launch", "terminal", p, d]` returns `["run", p, d, "--tab"]`; for `code` returns `["code", p, d]`; returns null for a wrong count or an unknown kind.
  - `internal static int Run(string[] args, Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Action<string> showError)`: returns 0 on success. When `CliArgs` is null it shows `"This shortcut is broken. Make it again from the profile manager's Folders tab."` and returns 2. When the CLI exits non-zero it shows the CLI's trimmed stderr, or `"Claude couldn't be started."` if stderr is empty, and returns 1.
  - The production `runCli` runs `HelperExePath.Resolve()` hidden (`CreateNoWindow`, stdout and stderr redirected and both drained, working directory = the folder if it exists, else temp). This mirrors `HiddenAutoOnce` and `TrayContext.OpenInCode`.
  - The production `showError` is `MessageBox.Show(text, "clauderoo", OK, Warning)`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void CliArgs_Terminal() =>
    Assert.Equal(["run", "work", @"C:\a b", "--tab"], ShortcutLaunch.CliArgs(["--launch", "terminal", "work", @"C:\a b"]));
[Fact] public void CliArgs_Code() =>
    Assert.Equal(["code", "work", @"C:\a"], ShortcutLaunch.CliArgs(["--launch", "code", "work", @"C:\a"]));
[Theory, InlineData("cursor"), InlineData("")]
public void CliArgs_UnknownKind_Null(string kind) => Assert.Null(ShortcutLaunch.CliArgs(["--launch", kind, "w", @"C:\a"]));
[Fact] public void CliArgs_WrongCount_Null() => Assert.Null(ShortcutLaunch.CliArgs(["--launch", "terminal", "w"]));
[Fact] public void Run_CliFails_ShowsItsError()
{
    string? shown = null;
    var code = ShortcutLaunch.Run(["--launch", "terminal", "gone", @"C:\a"], _ => (1, "Unknown profile 'gone'. Known: work.\n"), s => shown = s);
    Assert.Equal(1, code); Assert.Equal("Unknown profile 'gone'. Known: work.", shown);
}
[Fact] public void Run_Broken_ShowsBrokenMessage_DoesNotRunCli()
{
    var ran = false; string? shown = null;
    Assert.Equal(2, ShortcutLaunch.Run(["--launch", "x"], _ => { ran = true; return (0, ""); }, s => shown = s));
    Assert.False(ran); Assert.StartsWith("This shortcut is broken.", shown);
}
[Fact] public void Run_Success_ShowsNothing() =>
    Assert.Equal(0, ShortcutLaunch.Run(["--launch", "code", "w", @"C:\a"], _ => (0, ""), _ => Assert.Fail("no message")));
```

(The CLI's own `run` and `code` errors already cover a missing profile, with `Unknown profile '…'`, and a missing folder, with `Folder not found: …`. These tests pin that the tray passes those errors through unchanged.)

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ShortcutLaunchTests`
Expected: compile failure.

- [ ] **Step 3: Implement `ShortcutLaunch` and wire it into `Program.Main`**

Add `if (args.Length > 0 && string.Equals(args[0], DesktopShortcut.LaunchArgument, OrdinalIgnoreCase)) { ApplicationConfiguration.Initialize(); return ShortcutLaunch.Run(args, …production…); }`. It goes before the mutex, so it works whether the tray is running or not.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ShortcutLaunchTests`
Expected: all PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Clauderoo.Tray/ShortcutLaunch.cs src/Clauderoo.Tray/Program.cs tests/Clauderoo.Core.Tests/ShortcutLaunchTests.cs
git commit -m "feat: tray --launch starts a profile's session or VS Code without a console"
```

### Task 3: Shortcut dialog and Folders-tab button

**Files:**
- Create: `src/Clauderoo.Tray/ShortcutDialog.cs`
- Modify: `src/Clauderoo.Tray/ProfilesForm.cs`: add `_shortcut = Btn("Desktop s&hortcut…")` to `folderButtons` under `_removeFolder` (the folder-buttons block around line 367) and enable it whenever a profile is selected. Its handler opens the dialog with the selected mapped folder, else `_pm.Get(name).StartDir`, else null. After Create it calls `SetResult($"Made a desktop shortcut: {fileName}.", SystemColors.ControlText)`.
- Test: `tests/Clauderoo.Core.Tests/ShortcutDialogTests.cs` (`[Collection(WinFormsCollection.Name)]`, like `SharingDialogTests`)

**Interfaces:**
- Consumes: `DesktopShortcut.DefaultName`, `PathFor`, `Write`, `TrayExe`; `EditorLaunch.Resolve(EditorLaunch.VsCode)` (it throws `ClauderooException` with the "not found on PATH" message).
- Produces: `sealed class ShortcutDialog : Form`
  - `internal ShortcutDialog(string profile, string? initialDir, string desktopDir, Func<string, bool> confirmReplace, Func<string> trayExe, Action checkVsCode)`
  - `internal string? CreatedPath { get; }`: set after a successful Create
  - Test hooks: `internal string FolderForTest { get; set; }`, `internal string NameForTest { get; set; }`, `internal ShortcutKind KindForTest { get; set; }`, `internal bool CreateEnabledForTest`, `internal string ErrorForTest`, `internal void CreateForTest()`

Behaviour:
- Fields: Folder (read-only text box with Browse…), Opens in (radio buttons: Terminal, the default, and VS Code), and Name.
- The Name follows `DefaultName` until the user edits it. After that, changing the folder no longer overwrites it.
- Create is enabled only when the folder is non-empty, exists, and the name is non-blank.
- On Create:
  - If VS Code is chosen, call `checkVsCode()`. On `ClauderooException`, show its message in the error label and keep the dialog open.
  - Compute `PathFor(desktopDir, name)`. If that file exists, call `confirmReplace(path)`. If that returns false, stay open and write nothing.
  - Call `DesktopShortcut.Write(...)`, set `CreatedPath`, and close with OK.

- [ ] **Step 1: Write the failing tests**

```csharp
// desktopDir = a temp dir; trayExe = () => a temp file path; checkVsCode = () => { }
[Fact] public void NoFolder_CreateDisabled()        // initialDir null → CreateEnabledForTest false, NameForTest == ""
[Fact] public void InitialFolder_FillsDefaultName() // initialDir C:\..\app (existing temp dir) → NameForTest == "Claude · work · <dirname>", Create enabled
[Fact] public void EditedName_SurvivesFolderChange()// set NameForTest = "Mine"; set FolderForTest = other dir → NameForTest == "Mine"
[Fact] public void Create_WritesLnk()               // CreateForTest → file exists at PathFor(desktop, name); DesktopShortcut.Read(..).Arguments contains "terminal"; CreatedPath set
[Fact] public void Create_VsCodeMissing_ShowsError_WritesNothing() // checkVsCode throws ClauderooException("VS Code ('code') was not found on PATH…") → ErrorForTest starts with "VS Code ('code') was not found", no file
[Fact] public void Create_Existing_Declined_KeepsFile()  // pre-create the .lnk path with bytes "x"; confirmReplace => false → file content still "x", CreatedPath null
[Fact] public void Create_Existing_Accepted_Replaces()   // confirmReplace => true → Read() succeeds, CreatedPath set
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ShortcutDialogTests`
Expected: compile failure.

- [ ] **Step 3: Implement `ShortcutDialog` and the button**

Match `InputDialog` and `SharingDialog` for fonts, padding and DPI scaling (`AutoScaleMode.Dpi`, `FormBorderStyle.FixedDialog`, Create as `AcceptButton`, Cancel as `CancelButton`). In `ProfilesForm`, the production `confirmReplace` is a Yes/No `MessageBox` reading `"<file> is already on your desktop. Replace it?"`. The production `checkVsCode` is `() => EditorLaunch.Resolve(EditorLaunch.VsCode)`. `desktopDir` is `Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)`.

- [ ] **Step 4: Run the whole test suite**

Run: `dotnet test`
Expected: all PASS, including the existing `ProfilesLayoutTests`. If a layout test counts the Folders-tab buttons, update its expected count and say so in the commit.

- [ ] **Step 5: Docs**

- README: in the Features bullet for the profile manager, change **Folders** to "(projects that use the profile, where Start session opens, and **Desktop shortcut…** to start Claude in a folder from an icon, in a terminal or VS Code)".
- CHANGELOG `[Unreleased]`: add `### Added` with "**Desktop shortcut…** on the profile manager's Folders tab: an icon that starts Claude as that profile in a chosen folder, in your terminal or in VS Code."

- [ ] **Step 6: Manual check**

Publish both projects and run `publish\clauderoo.exe install`, following the README's "Build from source". This matters because shortcuts target the installed `clauderoow.exe`, and an older installed copy doesn't know `--launch`. Then open the profile manager, make one Terminal shortcut and one VS Code shortcut, and double-click each one. Expected: the session or VS Code opens in that folder under the profile, with no console flash. Then rename the profile and double-click again. Expected: a message box shows "Unknown profile '…'".

- [ ] **Step 7: Commit**

```bash
git add src/Clauderoo.Tray/ShortcutDialog.cs src/Clauderoo.Tray/ProfilesForm.cs tests/Clauderoo.Core.Tests/ShortcutDialogTests.cs README.md CHANGELOG.md
git commit -m "feat: Desktop shortcut… on the profile manager's Folders tab"
```
