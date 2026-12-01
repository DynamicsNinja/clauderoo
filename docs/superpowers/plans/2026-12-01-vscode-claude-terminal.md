# Start Claude in VS Code's Terminal Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `cr code --claude` and a ticked shortcut checkbox make a VS Code window open with Claude already running in its integrated terminal, under the window's profile.

**Architecture:**
- `--claude` writes a fixed `Claude (clauderoo)` folder-open task into `<dir>/.vscode/tasks.json` (Core `VsCodeTasks`) and adds the `CLAUDEROO_START_CLAUDE=1` marker to the editor environment.
- The task runs the new `cr code-session`. That command starts Claude like `run <CLAUDEROO_PROFILE> <cwd>` only when the marker is present.
- Shortcuts gain an optional fifth argument, `--claude`, which the tray passes through to `clauderoo code`.

**Tech Stack:** .NET 10, WinForms, xUnit, System.Text.Json (`JsonNode`).

**Spec:** `docs/superpowers/specs/2026-12-01-vscode-claude-terminal-design.md`

## Global Constraints

- Marker variable: `CLAUDEROO_START_CLAUDE`, value `1`. Profile variable: `WhichProfile.SessionVar` (`CLAUDEROO_PROFILE`).
- Task: label `Claude (clauderoo)`, `type: "process"`, `command: "cr"`, `args: ["code-session"]`, `runOptions: { runOn: "folderOpen" }`, `presentation: { reveal: "always", focus: true, panel: "dedicated" }`, `problemMatcher: []`. A new file gets `"version": "2.0.0"`.
- Never rewrite a `tasks.json` that has comments or doesn't parse. Never drop or reorder other tasks or top-level keys.
- `code-session` without the marker prints `Not opened by clauderoo with --claude; nothing to start.` and exits 0.
- Shortcuts made by 0.5.0 (4 arguments, no `--claude`) must keep working unchanged.
- The checkbox is labelled `Start Claude in VS Code's terminal`, is visible only for VS Code, and is ticked by default.

## Review Focus

1. A `tasks.json` with `//` or `/* */` comments, or a trailing comma, is left byte-for-byte unchanged, and the user is told what to add → test in Task 1.
2. A comment marker inside a JSON string (`"command": "http://x"`) is not mistaken for a comment → test in Task 1.
3. Running `--claude` twice on the same folder adds the task only once → test in Task 1.
4. A window opened by `cr code` *without* `--claude`, whose env still has `CLAUDEROO_PROFILE`, doesn't start Claude → test in Task 3.
5. An old 4-argument shortcut still maps to `code <p> <dir>` with no `--claude` → test in Task 2.

---

### Task 1: `VsCodeTasks` in Core (runs in parallel with Task 2)

**Files:**
- Create: `src/Clauderoo.Core/VsCodeTasks.cs`
- Test: `tests/Clauderoo.Core.Tests/VsCodeTasksTests.cs`

**Interfaces:**
- Produces:
  - `public enum TasksResult { Created, Added, AlreadyThere, LeftAlone }`
  - `public static class VsCodeTasks` with:
    - `public const string Label = "Claude (clauderoo)";`
    - `public static string FileIn(string dir)`: `<dir>\.vscode\tasks.json`
    - `public static string TaskJson()`: the task object as indented JSON, for the "add it by hand" message
    - `public static TasksResult Ensure(string dir)`: creates `.vscode` if needed; writes with `AtomicFile.WriteAllText`

- [ ] **Step 1: Write the failing tests** (each one uses a temp dir)

```csharp
[Fact] public void NoFile_Creates()          // Ensure → Created; parsed file: version "2.0.0", tasks[0] has every Global Constraints field with the exact values
[Fact] public void SecondCall_AlreadyThere() // Ensure twice → Created, then AlreadyThere; tasks.Count == 1
[Fact] public void OtherTasks_Added_Kept()   // existing {"version":"2.0.0","tasks":[{"label":"build"}],"inputs":[]} → Added; tasks == [build, ours] in that order; "inputs" kept
[Fact] public void NoTasksArray_Added()      // {"version":"2.0.0"} → Added; tasks == [ours]
[Theory, InlineData("{ // c\n\"version\":\"2.0.0\",\"tasks\":[] }"), InlineData("{ /* c */ \"tasks\":[] }"),
          InlineData("{\"tasks\":[],}"), InlineData("not json"), InlineData("[]")]
public void Unsafe_LeftAlone_Unchanged(string text) // → LeftAlone; file bytes identical to before
[Fact] public void SlashesInsideString_NotAComment() // {"version":"2.0.0","tasks":[{"label":"x","command":"http://a/*b*/"}]} → Added
[Fact] public void TaskJson_ContainsLabel()  // TaskJson() contains "\"label\": \"Claude (clauderoo)\""
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~VsCodeTasksTests`
Expected: compile failure.

- [ ] **Step 3: Implement**

- Spot comments with a small scanner that skips string literals and treats `//` or `/*` outside a string as a comment. If it finds one, return `LeftAlone`.
- Parse with default `JsonNode.Parse`, which is strict: no trailing commas and no comments. If parsing fails or the root isn't an object, return `LeftAlone`.
- If any task has `label == Label`, return `AlreadyThere`.
- Write the file back with `WriteIndented = true` and the relaxed encoder.

- [ ] **Step 4: Run the tests to verify they pass.** Same command, all PASS.

- [ ] **Step 5: Commit** `feat: add clauderoo's folder-open Claude task to .vscode/tasks.json`

### Task 2: Shortcut `--claude` pass-through and checkbox (runs in parallel with Task 1)

**Files:**
- Modify: `src/Clauderoo.Core/DesktopShortcut.cs`, `src/Clauderoo.Tray/ShortcutLaunch.cs`, `src/Clauderoo.Tray/ShortcutDialog.cs`
- Test: `tests/Clauderoo.Core.Tests/DesktopShortcutTests.cs`, `ShortcutLaunchTests.cs`, `ShortcutDialogTests.cs`

**Interfaces:**
- Produces:
  - `public const string StartClaudeArgument = "--claude";` on `DesktopShortcut`
  - `Arguments(ShortcutKind kind, string profile, string dir, bool startClaude = false)` appends `--claude` only when `kind == VsCode && startClaude`
  - `Write(lnkPath, kind, profile, dir, trayExe, bool startClaude = false)`
  - `ShortcutLaunch.CliArgs` accepts 4 arguments, as today, or 5 arguments when the fifth is `--claude` and the kind is `code`. It then returns `["code", p, dir, "--claude"]`. Any other fifth argument, or `--claude` with `terminal`, returns null.
  - `ShortcutDialog`: a checkbox `Start Claude in VS Code's terminal`, visible only while VS Code is selected and ticked by default. Its value goes to `Write`. Test hook: `internal bool StartClaudeForTest { get; set; }` and `internal bool StartClaudeVisibleForTest`.

- [ ] **Step 1: Write the failing tests**

```csharp
// DesktopShortcutTests
[Fact] public void Arguments_VsCodeStartClaude() => Assert.Equal(["--launch","code","w",@"C:\a","--claude"], DesktopShortcut.Arguments(ShortcutKind.VsCode,"w",@"C:\a",true));
[Fact] public void Arguments_TerminalIgnoresStartClaude() => Assert.Equal(4, DesktopShortcut.Arguments(ShortcutKind.Terminal,"w",@"C:\a",true).Count);
// ShortcutLaunchTests
[Fact] public void CliArgs_CodeClaude() => Assert.Equal(["code","w",@"C:\a","--claude"], ShortcutLaunch.CliArgs(["--launch","code","w",@"C:\a","--claude"]));
[Fact] public void CliArgs_OldFourArgCode_Unchanged() => Assert.Equal(["code","w",@"C:\a"], ShortcutLaunch.CliArgs(["--launch","code","w",@"C:\a"]));
[Theory, InlineData("terminal","--claude"), InlineData("code","--other")]
public void CliArgs_BadFifth_Null(string kind, string fifth) => Assert.Null(ShortcutLaunch.CliArgs(["--launch",kind,"w",@"C:\a",fifth]));
// ShortcutDialogTests
[Fact] public void StartClaude_OnlyForVsCode_DefaultTicked() // Kind=Terminal → not visible; Kind=VsCode → visible, StartClaudeForTest == true
[Fact] public void Create_VsCodeStartClaude_WritesFlag()     // Kind=VsCode, ticked → Read(..).Arguments ends with "--claude"
[Fact] public void Create_VsCodeUnticked_NoFlag()            // unticked → Arguments has no "--claude"
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter "FullyQualifiedName~DesktopShortcutTests|FullyQualifiedName~ShortcutLaunchTests|FullyQualifiedName~ShortcutDialogTests"`
Expected: compile failure.

- [ ] **Step 3: Implement.** Lay out the checkbox under the Opens-in radios, with the same spacing as the dialog's other rows. It must not touch README or CHANGELOG (Task 3 owns them).

- [ ] **Step 4: Run the tests to verify they pass.** Run the same command, then the full `dotnet test`.

- [ ] **Step 5: Commit** `feat: shortcuts can start Claude in VS Code's terminal`

### Task 3: `cr code --claude` and `cr code-session` (after Tasks 1 and 2 are merged)

**Files:**
- Modify: `src/Clauderoo.Core/EditorLaunch.cs`, `src/Clauderoo.Cli/TerminalCommands.cs`, `src/Clauderoo.Cli/Commands.cs` (KnownCommands, dispatch), `src/Clauderoo.Cli/Completion.cs`, `README.md`, `CHANGELOG.md`
- Test: `tests/Clauderoo.Core.Tests/CliTerminalTests.cs` (or a new `CodeSessionTests.cs`), `EditorLaunchTests.cs`

**Interfaces:**
- Consumes: `VsCodeTasks.Ensure`, `VsCodeTasks.FileIn`, `VsCodeTasks.TaskJson`, `TasksResult` (Task 1).
- Produces:
  - `EditorLaunch.StartClaudeVar = "CLAUDEROO_START_CLAUDE"`.
  - `EditorLaunch.Spec(cfg, paths, profile, dir, editor, bool startClaude = false)` adds `StartClaudeVar=1` to `ExtraEnv` when true. When false it adds nothing, and the marker is dropped from the inherited environment: extend `Drops` to include `StartClaudeVar`.
  - `code` accepts `--claude`:
    - It needs a folder (dir non-null); it already always resolves one.
    - It calls `VsCodeTasks.Ensure(dir)` *before* launching.
    - On `Created` it prints `Added a task to .vscode\tasks.json that starts Claude when the folder opens. VS Code asks once whether to allow automatic tasks; choose Allow.`
    - On `LeftAlone` it prints `Left <file> alone (it has comments or isn't plain JSON). Add this task to it to start Claude when the folder opens:` followed by `TaskJson()`.
    - `Added` and `AlreadyThere` print nothing extra.
    - `CodeUsage` becomes `Usage: clauderoo code [name] [dir] [--cursor | --editor <exe>] [--claude]`.
  - `code-session` (KnownCommands; not in the help text; in Completion's command list):
    - No positionals allowed.
    - If `Environment` `StartClaudeVar != "1"` or `SessionVar` is empty, it prints the Global Constraints message and returns 0.
    - Otherwise it runs exactly the in-place `run` path for `profile = SessionVar` and `dir = Environment.CurrentDirectory`, with the same token injection and preparation. Refactor the `run` in-place branch into a shared helper rather than duplicating it. Read the environment through an injectable `Func<string,string?>`, following `WhichProfile.Resolve`'s pattern, so tests don't touch the process environment.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Spec_StartClaude_SetsMarker()      // EditorLaunch.Spec(..., startClaude:true).ExtraEnv["CLAUDEROO_START_CLAUDE"] == "1"
[Fact] public void Spec_NoStartClaude_DropsMarker()   // startClaude:false → no key in ExtraEnv; DropEnv("CLAUDEROO_START_CLAUDE") == true
[Fact] public void CodeSession_NoMarker_NothingToStart()   // env has CLAUDEROO_PROFILE=work but no marker → exit 0, output contains "nothing to start", launch not called
[Fact] public void CodeSession_Marker_RunsProfileInPlace() // marker=1, profile=work, cwd temp → runInPlace called once; spec's CLAUDE_CONFIG_DIR is work's folder
[Fact] public void CodeSession_UnknownProfile_Errors()     // marker=1, profile=gone → ClauderooException "Unknown profile 'gone'"
[Fact] public void Code_Claude_WritesTaskBeforeLaunch()    // cr code work <tmp> --claude with a fake editor → tasks.json exists when launch is invoked; launch spec has the marker
[Fact] public void Code_Claude_CommentedTasks_PrintsTaskToAdd() // pre-existing commented tasks.json → unchanged, output contains "Left" and "Claude (clauderoo)"
[Fact] public void Code_WithoutClaude_NoTasksFile()        // cr code work <tmp> → no .vscode folder created
```

Follow the existing `cr code` tests in `CliTerminalTests.cs` for how the editor is faked and how launch is captured.

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/Clauderoo.Core.Tests --filter "FullyQualifiedName~CliTerminalTests|FullyQualifiedName~EditorLaunchTests|FullyQualifiedName~CodeSession"`
Expected: FAIL / compile failure.

- [ ] **Step 3: Implement.** Use the Interfaces above.

- [ ] **Step 4: Run the tests to verify they pass.** Run the focused tests, then the full `dotnet test`.

- [ ] **Step 5: Docs**
- README: add `[--claude]` to the `code` table row, with this sentence: "`--claude` also adds a task to the folder's `.vscode/tasks.json` that starts Claude in VS Code's terminal under the same profile when the folder opens (only for windows opened this way; VS Code asks once to allow automatic tasks)."
- README: in the Features "Desktop shortcut…" text, add "(for VS Code, optionally with Claude already running in its terminal)".
- README: add this sentence to the "VS Code and a running instance" section: "With `--claude`, the terminal sets the profile itself, so leftovers from VS Code's first start don't affect Claude there."
- CHANGELOG `[Unreleased]` › `### Added`: "**Start Claude in VS Code's terminal.** `cr code --claude`, and a new checkbox in the Desktop shortcut dialog, open VS Code with Claude already running in its terminal under the same profile."

- [ ] **Step 6: Commit** `feat: cr code --claude starts Claude in VS Code's terminal`
