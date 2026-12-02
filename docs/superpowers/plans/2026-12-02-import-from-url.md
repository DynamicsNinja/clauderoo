# Import From URL Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `cr import <https-url>` (and **File › Import › From a link…** in the profile manager) downloads a clauderoo export, shows a preview and asks before importing. Keys can be passed in the link's query string, which is masked everywhere, or as one header (a hidden prompt or an environment variable) that is sent only to the original host.

**Architecture:**
- Core gets `ImportSource` (fetch and masking) and `ProfileTransfer.PreviewImport` (a dry run of the existing import parsing).
- The CLI's `import` and a new tray dialog both use them.
- Tasks 1 and 2 (Core) run in parallel; Tasks 3 (CLI) and 4 (tray) run in parallel after them.

**Tech Stack:** .NET 10, HttpClient (SocketsHttpHandler, injectable), WinForms, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-02-import-from-url-design.md`

## Global Constraints

- **Allowed links:** only `https://`. An `http://` link fails with `Only https:// links are supported.` Other schemes aren't treated as URLs at all; they're file paths, as today.
- **Fetch limits:**
  - 1 MB cap, enforced while streaming (reuse `ProfileManager.MaxImportBytes`);
  - 30 s overall timeout;
  - at most 5 redirects, each of which must be `https`.
  - **Headers sent:** `User-Agent: clauderoo/<AppVersion.Current>`, plus the optional custom header.
- **Header key:** at most one, sent **only** when the request host equals the original link's host (case-insensitive). It's dropped on any redirect to another host. The value is never printed, logged or saved.
- **Masked link everywhere** (the preview's Source line, errors and AppLog): scheme + host + path, then `?…` if a query exists, and the fragment dropped. Example: `https://acct.blob.core.windows.net/cfg/team.json?…`.
- **GitHub rewriting:**
  - `https://github.com/{o}/{r}/blob/{ref}/{path}` becomes `https://raw.githubusercontent.com/{o}/{r}/{ref}/{path}`;
  - `https://gist.github.com/{user}/{id}` becomes `https://gist.githubusercontent.com/{user}/{id}/raw`.
  - The query string is kept on both.
- **Failure messages:**
  - HTTP error: `The link returned <code> <reason>.`
  - Too big: `<masked> is too big to be a clauderoo export (over 1 MB).`
  - Network: `Couldn't download <masked>: <message>`
  - Timeout: `Couldn't download <masked>: it took longer than 30 seconds.`
  - Invalid JSON or schema: the existing `Import` messages.
- **Confirmation:** `Import this? [y/N] `. Only `y` or `Y` imports; anything else, including EOF, cancels with `Nothing imported.`
- **Without a console:**
  - a link without `--yes` refuses with `Add --yes to import from a URL without a console.`
  - `--header` refuses with `--header needs a console to ask for the value; use --header-env <name>=<ENVVAR> instead.`
- **Header flags:**
  - `--header <name>` prompts `Value for header <name>: ` (hidden, via the existing secret reader).
  - `--header-env <name>=<ENVVAR>` reads the variable. An empty or missing variable fails with `Environment variable <ENVVAR> is not set.`
  - The header name must be a valid HTTP token; `Content-Length`, `Host` and `Transfer-Encoding` are refused.
- **Local files:** unchanged. No preview, no question, the same messages.
- **The preview never shows environment variable values.** Names only.

## Review Focus
1. A redirect from the original host to another host must not carry the header. It also must not carry it on a redirect back to the original host after a third host has been visited (decide per request against the original host) → test in Task 1.
2. A link whose query contains `sig=`, `key=` or `token=` never appears unmasked in any exception message, AppLog line or preview text → test in Tasks 1 and 3.
3. A server that sends no Content-Length and streams more than 1 MB is cut off, not read fully → test in Task 1.
4. The preview and the actual import agree, for example a profile that exists without `--force` shows "skip" and is indeed skipped → test in Task 2.
5. A cancelled confirmation leaves config.json untouched (byte-identical) → test in Task 3.

---

### Task 1: `ImportSource` in Core (parallel with Task 2)

**Files:** Create `src/Clauderoo.Core/ImportSource.cs`. Test: `tests/Clauderoo.Core.Tests/ImportSourceTests.cs`.

**Interfaces (produces):**
- `public sealed record ImportHeader(string Name, string Value)`. Its `ToString()` must not include `Value`, so override it.
- `public static class ImportSource` with:
  - `bool IsUrl(string arg)`: true for `https://` or `http://` (case-insensitive);
  - `Uri Normalize(string arg)`: does the GitHub and gist rewriting, and throws `ClauderooException` for `http://` and for invalid URLs;
  - `string Mask(Uri u)`: the masked form as defined in Global Constraints;
  - `void ValidateHeaderName(string name)`: throws `ClauderooException` for an invalid token or a forbidden name;
  - `Task<string> FetchAsync(Uri url, ImportHeader? header, HttpMessageHandler? handler = null, TimeSpan? timeout = null, CancellationToken ct = default)`.
- **Redirects:** set `AllowAutoRedirect = false` and follow them manually, so the per-hop host check can decide whether the header goes on each request. Read the body through a stream with a counting cap.

- [ ] **Step 1: Write the failing tests** (use a fake `HttpMessageHandler` that records each request's URI and headers and returns scripted responses):
  - `Normalize_GitHubBlob_ToRaw` and `Normalize_Gist_ToRaw`, with the query kept;
  - `Normalize_Http_Refused` (exact message);
  - `Mask_HidesQueryAndFragment`, `Mask_NoQuery_Unchanged`;
  - `Fetch_SendsUserAgent_AndHeaderToOriginalHost`;
  - `Fetch_RedirectToOtherHost_DropsHeader`, `Fetch_RedirectBackToOriginalHost_SendsHeaderAgain` (header present only on requests to the original host);
  - `Fetch_RedirectToHttp_Refused`, `Fetch_MoreThan5Redirects_Refused`;
  - `Fetch_HttpError_Message` (404 gives `The link returned 404 Not Found.`);
  - `Fetch_TooBig_NoContentLength_CutOff` (stream 2 MB; assert it throws and that fewer than about 1.1 MB were read);
  - `Fetch_Timeout_Message` (fake that delays, timeout set to 100 ms);
  - `Errors_NeverContainQuery` (a link with `?sig=SECRET123` in each failure path: the exception message doesn't contain `SECRET123`);
  - `Header_ToString_HidesValue`;
  - `ValidateHeaderName_RefusesBadAndForbidden`.
- [ ] **Step 2:** Run them to verify they fail: `dotnet test tests/Clauderoo.Core.Tests --filter FullyQualifiedName~ImportSourceTests`.
- [ ] **Step 3:** Implement. AppLog lines, if any, use `Mask` only.
- [ ] **Step 4:** Run the focused tests, then the full `dotnet test`.
- [ ] **Step 5: Commit** `feat: fetch an export from an https link, with masked keys and a host-pinned header`.

### Task 2: `PreviewImport` in Core (parallel with Task 1)

**Files:** Modify `src/Clauderoo.Core/ProfileTransfer.cs`. Test: `tests/Clauderoo.Core.Tests/ImportPreviewTests.cs`.

**Interfaces (produces):**
- `public enum PreviewAction { Create, Skip, Update }`
- `public sealed record PreviewProfile(string Name, PreviewAction Action, string ProviderText, IReadOnlyList<string> EnvNames, string? StartDir, bool NeedsSecret)`. `ProviderText` reads `Claude login`, `Vertex AI · <project> / <region>`, `API key (enter it after importing)` or `Claude token (enter it after importing)`.
- `public sealed record ImportPreview(IReadOnlyList<PreviewProfile> Profiles, IReadOnlyList<(string Dir, string Profile)> MappingsAdded, IReadOnlyList<(string Dir, string Profile, string MappedTo)> MappingsSkipped, bool HasAutoSwitch)`
- `public ImportPreview PreviewImport(string json, bool force)` on `ProfileManager`. It uses the **same** parsing and validation helpers as `Import` (refactor them out if needed; no duplicated rules), changes nothing on disk, and throws the same `ClauderooException` messages for invalid input.
- `public static string FormatPreview(ImportPreview p, string? sourceMasked, long? bytes)`: the compact text the CLI prints and the tray shows. For example:
  ```
  Source: https://host/team.json?… (2.3 KB)
  + work      Vertex AI · my-gcp-project / europe-west1   env: HTTPS_PROXY, ANTHROPIC_MODEL
  = personal  skip (exists; --force updates it)
  Folders: + C:\src\company → work   (skipped: C:\src\api, already mapped to personal)
  Auto-switch settings: included (imported turned off)
  ```

- [ ] **Step 1: Write the failing tests:**
  - `Preview_CreateSkipUpdate` (with and without `force`);
  - `Preview_MatchesImport` (preview, then import: the created, skipped and updated names equal the preview's);
  - `Preview_NoEnvValues` (an env value `SUPERSECRET` never appears in `FormatPreview`);
  - `Preview_SecretProviders_NeedSecret`;
  - `Preview_Mappings_AddedAndSkipped`;
  - `Preview_ChangesNothing` (config.json bytes are unchanged);
  - `Preview_InvalidJson_SameMessageAsImport`.
- [ ] **Step 2:** Run them to verify they fail.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the focused tests, then the full `dotnet test`.
- [ ] **Step 5: Commit** `feat: preview what an import would do`.

### Task 3: CLI `import` (after Tasks 1 and 2; parallel with Task 4)

**Files:** Modify `src/Clauderoo.Cli/Commands.cs` (import case, usage text, help line), `src/Clauderoo.Cli/Completion.cs` (`--yes`, `--header`, `--header-env`), `docs/commands.md`, `README.md` (one Features line if it fits), `CHANGELOG.md`. Test: `tests/Clauderoo.Core.Tests/CliImportUrlTests.cs`.

**Behaviour:**
- **Usage:** `clauderoo import <file|https-url> [--force] [--yes] [--header <name> | --header-env <name>=<ENVVAR>]`.
- **For a link:**
  1. Normalize it.
  2. Build the header: from `--header` via the injectable secret reader, or from `--header-env`.
  3. Fetch it, through an injectable fetch seam so tests don't need the network.
  4. `PreviewImport`, then print `FormatPreview`.
  5. If `--yes` wasn't given, ask using the existing ask-input seam (`AskInputFor`). Without a console, apply the refusal rules.
  6. On yes, call `Import(json, force)` and print the existing summary. On no, print `Nothing imported.` and exit 1.
- **`--header` and `--header-env` with a local file:** usage error.
- **Docs:**
  - the `import` row;
  - examples for a plain link, an Azure SAS link and `--header-env`;
  - a warning that a key typed in the link lands in shell history, preferring `--header-env`;
  - CHANGELOG `[Unreleased]` › Added: "**Import from a link.** `cr import https://…` (and **File › Import › From a link…**) downloads a team's shared profile export, shows what it will create and asks first. Keys can go in the link (always masked in output) or in one header (`--header` prompts for it, `--header-env` reads it from an environment variable)."

- [ ] **Step 1: Write the failing tests** (fake fetch seam):
  - `Url_PreviewThenYes_Imports`;
  - `Url_No_NothingImported_ConfigUnchanged`;
  - `Url_Eof_Cancels`;
  - `Url_Yes_Flag_SkipsQuestion`;
  - `Url_NoConsole_NoYes_Refuses`;
  - `Header_Prompt_UsesSecretReader_ValueNotInOutput`;
  - `HeaderEnv_ReadsVariable`, `HeaderEnv_Missing_Message`;
  - `Header_NoConsole_Refuses`;
  - `Header_WithLocalFile_UsageError`;
  - `LocalFile_Unchanged_NoQuestion`;
  - `Output_NeverContainsQueryOrHeaderValue`.
- [ ] **Step 2:** Run them to verify they fail.
- [ ] **Step 3:** Implement and write the docs.
- [ ] **Step 4:** Run the focused tests, then the full `dotnet test` (the help and completion consistency tests must pass).
- [ ] **Step 5: Commit** `feat: cr import from an https link, with preview and header keys`.

### Task 4: Tray "From a link…" (after Tasks 1 and 2; parallel with Task 3)

**Files:**
- Create `src/Clauderoo.Tray/ImportLinkDialog.cs`.
- Modify `src/Clauderoo.Tray/ProfilesForm.cs`: **File › Import…** becomes a submenu with **From a file…** (today's behaviour) and **From a link…**. Keep the `&Import` access key.
- Test: `tests/Clauderoo.Core.Tests/ImportLinkDialogTests.cs`.

**Behaviour:**
- The dialog has:
  - a **Link** box;
  - an optional **Header name** box and a **Header value** box (masked, `UseSystemPasswordChar`);
  - a **Preview** button, a read-only multiline preview box, **Import** (enabled only after a successful preview of the current inputs) and **Cancel**.
- **Preview** runs `ImportSource.FetchAsync` off the UI thread, then `PreviewImport` and `FormatPreview`. Errors show in the dialog.
- **Import** runs the existing import through the write gate, then shows the existing `TrayText.ImportSummary` message box.
- Changing any input disables **Import** until the next Preview.
- The header value is never stored. It's cleared when the dialog closes.
- **Constructor seams for tests:** a fetch function, a preview function and an import function.

- [ ] **Step 1: Write the failing tests:**
  - `ImportDisabledUntilPreview`;
  - `EditingLinkAfterPreview_DisablesImport`;
  - `Preview_ShowsFormattedText_MaskedSource`;
  - `Preview_Error_ShownInDialog`;
  - `HeaderValue_Masked_NotInPreview`;
  - `Import_CallsImportWithForceChoice`. There's also a **Update existing profiles** checkbox, which maps to `force`, default off.
- [ ] **Step 2:** Run them to verify they fail.
- [ ] **Step 3:** Implement. Follow the existing dialogs' look, DPI and test-hook patterns (`ShortcutDialog`, `HotkeyDialog`).
- [ ] **Step 4:** Run the focused tests, then the full `dotnet test`.
- [ ] **Step 5: Commit** `feat: import profiles from a link in the profile manager`.
