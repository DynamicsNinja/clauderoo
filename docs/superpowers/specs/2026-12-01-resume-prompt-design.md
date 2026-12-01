# Resume the previous conversation when a shortcut opens Claude

## Intent
Reopening a project usually means carrying on with the last conversation there. A shortcut should be able to do that,
or ask, instead of always starting fresh. This applies both in a terminal and in VS Code's terminal.

## Goals
- A per-shortcut setting **Previous conversation** in the Create desktop shortcut dialog, with three choices:
  - **Resume the last one** (`last`). This is the default for new shortcuts.
  - **Ask** (`ask`).
  - **Start new** (`new`).
- The setting applies to Terminal shortcuts. It also applies to VS Code shortcuts when **Start Claude in VS Code's terminal** is ticked; otherwise it is hidden, because nothing starts Claude.
- `last` starts Claude with `--resume <id>`, where `<id>` is the latest conversation of that profile whose folder is the shortcut's folder.
- `ask` shows, in the same console Claude is about to use:
  `Last conversation here: <when, e.g. "2 hours ago"> — "<first prompt, trimmed>"` then `Resume it? [Y/n] `.
  - Enter or `y` resumes it with `--resume <id>`. `n` starts new.
- If there is no previous conversation for that profile in that folder, nothing is asked and Claude starts new, in every mode.
- The same works from the command line:
  - `cr start|run [name] [dir] --previous last|ask|new`;
  - `cr code … --claude --previous last|ask|new`.
  - Without `--previous`, behaviour is unchanged (new).
- Shortcuts made with 0.5.0 or 0.6.0 (no setting in them) behave exactly as before: they start new.

## Non-goals
- No list or picker of older conversations. Claude's own `/resume` still covers that.
- No resuming in the VS Code Claude extension's panel. Only the terminal Claude is covered.
- No cross-profile resume. That stays in **Continue a conversation…**.

## Anti-goals
- Resuming a different conversation from the one shown in the question.
- A question that blocks a launch that can't take input. If stdin isn't interactive, `ask` starts new and prints one line saying why.
- Overriding what the user passed explicitly. If the extra Claude args (after `--`) already contain `--resume`, `-r`, `--continue` or `-c`, the setting is ignored.

## Approaches
- **A. clauderoo asks in the console and resumes the exact id (picked).** This uses clauderoo's existing conversation index.
- B. Map to Claude's `--continue` and `--resume` picker. "Ask" would become a full list, and which conversation gets resumed would be opaque.
- C. Ask with a Windows dialog on double-click. It wouldn't cover the CLI, and it adds a popup per launch.

The user picked A.

## Design (calls made by Claude; open to correction)
- **Finding it (Core).** A new `PreviousConversation.Latest(pm, profile, dir)` uses `ConversationIndex.List(pm, profile)`, non-isolated only. It returns the newest by `When` whose `Cwd` equals `dir`: full path, case-insensitive, trailing separator trimmed. `Cwd == null` entries are skipped.
- **Deciding (Core, pure).** `PreviousConversation.Args(mode, latest, extraClaudeArgs, ask)` returns the Claude args to add: `["--resume", id]` or none. `ask` is an injected `Func<Conversation, bool?>`, where null means it couldn't ask.
- **Where it runs.**
  - The in-place `run` path, and `code-session` with it, calls the decision just before starting Claude.
  - `start/run --tab` carries `--previous <mode>` into the new tab's `run` command line, so the question appears in the new tab, not in the hidden launcher.
  - `cr code --claude --previous X` sets `CLAUDEROO_PREVIOUS=X` in the editor env, and `code-session` reads it.
  - When `--previous` is absent, `CLAUDEROO_PREVIOUS` is always set explicitly to `new`, so a value inherited from VS Code's first start can't leak. This is the same lesson as the start marker.
- **Shortcut arguments.** The `--launch` form gains an optional `--previous <mode>` after the existing arguments:
  - `--launch terminal p dir --previous last`;
  - `--launch code p dir --claude --previous ask`.
  - The tray passes it through. Old 4- and 5-argument forms still parse and mean `new`.
- **Wording.** "When" uses the same relative style the Continue-a-conversation window uses, if one exists (reuse it); otherwise "N minutes/hours/days ago". The first prompt is trimmed to `ConversationIndex.PromptLength` and shown in quotes, or `(no prompt text)` if it is missing.

## Left to the builder
- The dialog layout for the three radio buttons, matching the dialog's existing rows.
- How `NewWindow` threads the flag into both the cmd and PowerShell tab command lines.
- Tests:
  - finding the latest by folder (other folders, other profiles, isolated and null `Cwd` ignored);
  - decision cases for each mode × found/none × explicit Claude args × can't-ask;
  - the console prompt's parsing (Enter, `y` and `Y` resume; `n` and `N` start new; anything else asks once more, then starts new);
  - `--previous` on `start`, `run` and `--tab` command lines (cmd and pwsh);
  - `code --claude --previous`, and the env override when it is absent;
  - `--launch` parsing of all forms;
  - the dialog setting's default and its visibility rules.
- README (`start`/`run`/`code` rows, shortcut text) and a CHANGELOG `[Unreleased]` entry.
