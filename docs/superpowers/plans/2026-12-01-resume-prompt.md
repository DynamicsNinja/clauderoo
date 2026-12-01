# Resume Prompt Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A per-shortcut **Previous conversation** setting (`last` / `ask` / `new`), plus `--previous` on `cr start`, `cr run` and `cr code --claude`. It resumes, or offers to resume, the latest conversation for that profile in that folder before Claude starts, in a terminal or in VS Code's terminal.

**Architecture:**
- Core `PreviousConversation` finds the latest conversation for a profile and folder, decides the Claude args, and runs the console question (Task 1).
- The shortcut writer, the tray pass-through and the dialog carry the mode (Task 2).
- The CLI threads `--previous` through `start`/`run` (in place and `--tab`), `code --claude` (`CLAUDEROO_PREVIOUS`) and `code-session`, then calls Task 1 just before launching (Task 3).
- Tasks 1 and 2 run in parallel; Task 3 follows.

**Tech Stack:** .NET 10, WinForms, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-01-resume-prompt-design.md`

## Global Constraints

- Mode ids are `last`, `ask` and `new`. The flag is `--previous <mode>`, and the env var is `CLAUDEROO_PREVIOUS`.
- With no flag, or with an old shortcut, the mode is `new`, which is today's behaviour.
- Dialog labels are **Previous conversation**: `Resume the last one` / `Ask` / `Start new`. `Resume the last one` is the default for new shortcuts.
- The question text is `Last conversation here: <ago> — "<first prompt>"`, then on the next line the prompt `Resume it? [Y/n] `.
  - Enter, `y` or `Y` means resume. `n` or `N` means new. Anything else asks once more, then starts new.
  - If the first prompt is missing, show `(no prompt text)`. Trim it to `ConversationIndex.PromptLength`.
- **`<ago>` format:** under 1 min `just now`; under 1 h `N minutes ago`; under 1 day `N hours ago`; else `N days ago`. Use the singular for 1 (`1 hour ago`).
- If no conversation of that profile (non-isolated) has `Cwd` equal to the folder (full path, case-insensitive, trailing separator trimmed), start new and don't ask.
- Resume with `["--resume", <id>]`.
- If the extra Claude args already contain `--resume`, `-r`, `--continue` or `-c`, add nothing.
- **Can't ask** (stdin redirected, or EOF on read): start new and print `Can't ask about the previous conversation here (no console input); starting a new one.`
- `CLAUDEROO_PREVIOUS` is always set explicitly by `cr code` (`new` when there's no flag), so an inherited value can't leak.

## Review Focus

1. EOF on stdin mid-question (a closed pipe) → start new, never hang or crash → test in Task 1.
2. A conversation in a *sub*-folder of the shortcut folder is not "here" → test in Task 1.
3. Old 4- and 5-argument `--launch` forms still parse and mean `new` → test in Task 2.
4. `--tab` with the PowerShell shell carries `--previous` into the encoded tab script → test in Task 3.
5. A VS Code window opened without `--previous` after one opened with `--previous last` doesn't resume (explicit `new` override) → test in Task 3.

---

### Task 1: `PreviousConversation` in Core (runs in parallel with Task 2)

**Files:**
- Create: `src/Clauderoo.Core/PreviousConversation.cs`
- Test: `tests/Clauderoo.Core.Tests/PreviousConversationTests.cs`

**Interfaces:**
- Produces:
  - `public enum PreviousMode { New, Last, Ask }`
  - `public static class PreviousConversation` with:
    - `public const string Flag = "--previous"; public const string EnvVar = "CLAUDEROO_PREVIOUS";`
    - `public static bool TryParse(string? s, out PreviousMode m)`: case-insensitive `last` / `ask` / `new`; null or empty → false
    - `public static string Id(PreviousMode m)`: `"last"`, `"ask"` or `"new"`
    - `public static Conversation? Latest(IEnumerable<Conversation> all, string profile, string dir)`: pure, filters as in Global Constraints
    - `public static Conversation? Latest(ProfileManager pm, string profile, string dir)`: wraps `ConversationIndex.List(pm, profile)`
    - `public static string Ago(DateTimeOffset when, DateTimeOffset now)`
    - `public static bool? AskConsole(Conversation c, TextReader input, TextWriter output, DateTimeOffset now)`: true means resume, false means new, null means it couldn't ask (EOF)
    - `public static IReadOnlyList<string> Args(PreviousMode mode, Conversation? latest, IReadOnlyList<string> extraClaudeArgs, Func<Conversation, bool?> ask, TextWriter output)`: returns `[]` or `["--resume", id]`, and prints the can't-ask line when `ask` returns null

- [ ] **Step 1: Write the failing tests**

```csharp
// Build Conversations directly with the record ctor: (Id, Profile, Isolated, Slug, Cwd, When, FirstPrompt, FilePath)
[Fact] public void Latest_PicksNewestInFolder()        // two in C:\p (old/new), one in C:\other → new one
[Fact] public void Latest_IgnoresSubfolderOtherProfileIsolatedNullCwd() // C:\p\sub, profile "x", Isolated=true, Cwd=null → null
[Fact] public void Latest_FolderMatchIgnoresCaseAndTrailingSlash()     // Cwd "c:\P\" matches dir "C:\p"
[Theory, InlineData("last",PreviousMode.Last), InlineData("ASK",PreviousMode.Ask), InlineData("new",PreviousMode.New)]
public void TryParse_Known(string s, PreviousMode m)
[Theory, InlineData(null), InlineData(""), InlineData("resume")] public void TryParse_Unknown(string? s)
[Theory, InlineData(30,"just now"), InlineData(60,"1 minute ago"), InlineData(150,"2 minutes ago"), InlineData(3600,"1 hour ago"),
          InlineData(7300,"2 hours ago"), InlineData(86400,"1 day ago"), InlineData(3*86400,"3 days ago")]
public void Ago_Formats(int seconds, string expected)
[Theory, InlineData("\n",true), InlineData("y\n",true), InlineData("Y\n",true), InlineData("n\n",false), InlineData("N\n",false),
          InlineData("x\ny\n",true), InlineData("x\nq\n",false), InlineData("",null)]
public void AskConsole_Answers(string typed, bool? expected) // output contains "Last conversation here: " and "Resume it? [Y/n] "; with FirstPrompt null contains "(no prompt text)"
[Fact] public void Args_New_Empty()
[Fact] public void Args_Last_Resumes()                  // ["--resume", id]; ask never called
[Fact] public void Args_Ask_YesNo()                     // ask→true gives resume; ask→false gives []
[Fact] public void Args_Ask_CantAsk_StartsNewWithNote() // ask→null gives [], output contains "Can't ask about the previous conversation here"
[Fact] public void Args_NoLatest_NeverAsks()            // latest null, mode Ask → [], ask never called
[Theory, InlineData("--resume"), InlineData("-r"), InlineData("--continue"), InlineData("-c")]
public void Args_ExplicitClaudeArg_Wins(string a)       // mode Last, extra [a] → []
```

- [ ] **Step 2: Run them to verify they fail.** Run `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~PreviousConversationTests` and expect a compile failure.

- [ ] **Step 3: Implement.** Copy the exact strings from Global Constraints.

- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.

- [ ] **Step 5: Commit** `feat: find and offer the previous conversation in a folder`

### Task 2: Shortcut setting and pass-through (runs in parallel with Task 1)

**Files:**
- Modify: `src/Clauderoo.Core/DesktopShortcut.cs`, `src/Clauderoo.Tray/ShortcutLaunch.cs`, `src/Clauderoo.Tray/ShortcutDialog.cs`
- Test: `DesktopShortcutTests.cs`, `ShortcutLaunchTests.cs`, `ShortcutDialogTests.cs`

**Interfaces:**
- Produces:
  - `Arguments(kind, profile, dir, bool startClaude = false, string? previous = null)` appends `--previous <previous>` when `previous` is non-null and Claude would start: always for Terminal, and for VS Code only with `startClaude`. It goes after `--claude`.
  - `Write(..., bool startClaude = false, string? iconPath = null, string? previous = null)` passes it through.
  - `ShortcutLaunch.CliArgs` accepts the current 4- and 5-argument forms plus a trailing `--previous <last|ask|new>`:
    - `["--launch","terminal",p,d,"--previous",m]` → `["run",p,d,"--tab","--previous",m]`
    - `["--launch","code",p,d,"--claude","--previous",m]` → `["code",p,d,"--claude","--previous",m]`
    - `--previous` on a `code` shortcut without `--claude`, an unknown mode, or a dangling flag → null.
  - Use literal strings `"--previous"` and `last|ask|new` here, not Task 1's types, since the tasks run in parallel.
  - Dialog:
    - a **Previous conversation** row with three radio buttons, `Resume the last one` (checked by default), `Ask` and `Start new`;
    - visible for Terminal, and for VS Code only while "Start Claude in VS Code's terminal" is ticked;
    - the chosen mode goes to `Write(previous: "last"|"ask"|"new")`.
  - Test hooks: `internal string PreviousForTest { get; set; }` and `internal bool PreviousVisibleForTest`.

- [ ] **Step 1: Write the failing tests**

```csharp
// DesktopShortcutTests
[Fact] public void Arguments_TerminalPrevious() => Assert.Equal(["--launch","terminal","w",@"C:\a","--previous","last"], DesktopShortcut.Arguments(ShortcutKind.Terminal,"w",@"C:\a",previous:"last"));
[Fact] public void Arguments_VsCodeClaudePrevious() // VsCode, startClaude true, "ask" → [..,"--claude","--previous","ask"]
[Fact] public void Arguments_VsCodeNoClaude_NoPrevious() // VsCode, startClaude false, "ask" → 4 items
// ShortcutLaunchTests
[Fact] public void CliArgs_TerminalPrevious()   // → ["run","w",@"C:\a","--tab","--previous","last"]
[Fact] public void CliArgs_CodeClaudePrevious() // → ["code","w",@"C:\a","--claude","--previous","ask"]
[Fact] public void CliArgs_OldForms_Unchanged() // 4-arg terminal, 4-arg code, 5-arg code --claude → as today
[Theory] // each → null
[InlineData("code","--previous","last",null)] [InlineData("terminal","--previous","maybe",null)] [InlineData("terminal","--previous",null,null)]
public void CliArgs_BadPrevious_Null(string kind, string a, string? b, string? c)
// ShortcutDialogTests
[Fact] public void Previous_DefaultLast_VisibleForTerminal()
[Fact] public void Previous_VsCode_VisibleOnlyWithStartClaude()
[Fact] public void Create_WritesPrevious()      // Terminal + "ask" → Read(lnk).Arguments ends with "--previous ask"
```

- [ ] **Step 2: Run them to verify they fail.** Run `dotnet test tests/Clauderoo.Core.Tests --filter "FullyQualifiedName~DesktopShortcutTests|FullyQualifiedName~ShortcutLaunchTests|FullyQualifiedName~ShortcutDialogTests"`.

- [ ] **Step 3: Implement.** Follow the dialog's existing row, DPI and test-hook patterns. Keep all existing behaviour (icon row, Start Claude, the tasks.json check, confirms, re-entry guard). Don't touch README or CHANGELOG.

- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.

- [ ] **Step 5: Commit** `feat: shortcut setting for the previous conversation`

### Task 3: CLI `--previous` (after Tasks 1 and 2 are merged)

**Files:**
- Modify: `src/Clauderoo.Cli/Commands.cs` (`start`/`run`, `StartInPlace`, `code-session`), `src/Clauderoo.Cli/TerminalCommands.cs` (`code`), `src/Clauderoo.Core/Launcher.cs` (`NewWindow` and the cmd and PowerShell tab command builders), `src/Clauderoo.Core/EditorLaunch.cs` (`Spec`), `src/Clauderoo.Cli/Completion.cs`, `README.md`, `CHANGELOG.md`
- Test: `CliTests.cs` / `CliTerminalTests.cs` / `LauncherTests.cs` / `LauncherShellTests.cs` / `EditorLaunchTests.cs`

**Interfaces:**
- Consumes: Task 1's `PreviousConversation.*` and `PreviousMode`.
- Produces:
  - **`start` / `run`** accept `--previous <mode>`; an unknown mode raises a usage error that names `last|ask|new`. In place, `StartInPlace` adds `PreviousConversation.Args(mode, Latest(pm, profile, dir), claudeArgs, c => AskConsole(c, input, output, now), output)` to the Claude args. `input` is the console when stdin isn't redirected; otherwise ask returns null. Make it injectable for tests.
  - **`--tab`:** `Launcher.NewWindow(..., string? previous = null)` puts `--previous <mode>` into the tab's `run` command, for both cmd and PowerShell.
  - **`code`** accepts `--previous` only with `--claude`; otherwise it's a usage error. `EditorLaunch.Spec(..., string previous = "new")` always sets `CLAUDEROO_PREVIOUS` (explicit `new` when there's no flag) and drops the inherited one.
  - **`code-session`** reads `CLAUDEROO_PREVIOUS` through the existing injectable env reader. It defaults to `new` when the value is missing or unknown, then behaves like in-place `run` with that mode.
  - **Completion:** `--previous` for `start`, `run` and `code`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Run_PreviousLast_AddsResumeId()           // fake conversation index via a test profile folder with a jsonl in projects/<slug> for cwd → spec args contain "--resume", id
[Fact] public void Run_PreviousAsk_NoInput_StartsNew()       // input redirected/empty → no --resume; output contains "Can't ask"
[Fact] public void Run_PreviousNew_NoResume()
[Fact] public void Run_PreviousUnknown_UsageError()
[Fact] public void Tab_Cmd_CarriesPrevious()                 // NewWindow cmd command line contains "--previous last"
[Fact] public void Tab_Pwsh_CarriesPrevious()                // decode the encoded script and assert it contains "--previous" and "last"
[Fact] public void Code_ClaudePrevious_SetsEnv()             // ExtraEnv["CLAUDEROO_PREVIOUS"] == "ask"
[Fact] public void Code_NoPrevious_SetsExplicitNew()         // ExtraEnv["CLAUDEROO_PREVIOUS"] == "new"; DropEnv matches it
[Fact] public void Code_PreviousWithoutClaude_UsageError()
[Fact] public void CodeSession_ReadsPrevious()               // marker matches, CLAUDEROO_PREVIOUS=last, a conversation exists → --resume id in spec
```

Look at the existing `ConversationTests.cs` for how test conversations are laid out on disk.

- [ ] **Step 2: Run them to verify they fail.**

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run the tests to verify they pass,** then run the full `dotnet test`.

- [ ] **Step 5: Docs**
  - README: add `[--previous last|ask|new]` to the `start`/`run` and `code` rows, with this sentence: "`--previous` resumes the latest conversation of that profile in that folder (`last`), asks first (`ask`), or starts fresh (`new`, the default)."
  - README: in the shortcut text, add ", and whether to resume the previous conversation there".
  - CHANGELOG `[Unreleased]` › `### Added`: "**Resume the previous conversation.** Desktop shortcuts (and `cr start`/`run`/`code --claude` with `--previous`) can resume the last conversation in that folder, or ask first, in a terminal or in VS Code's terminal."

- [ ] **Step 6: Commit** `feat: --previous resumes or offers the last conversation in a folder`
