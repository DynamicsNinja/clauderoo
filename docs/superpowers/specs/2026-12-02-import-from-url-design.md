# Import profiles from a URL

## Intent
A team lead publishes the company's clauderoo export (for example the Vertex project, region, models, environment
and folder mappings, but never secrets) at a URL, and a new team member is set up with one command:
`cr import https://…/company-vertex.json`. `export` and `import` already exist; this adds the URL source and a preview,
because a file from someone else's link deserves a look before it changes anything.

## Goals
- `cr import <file-or-url> [--force] [--yes]`.
  - **A URL** (`https://` only): download it (1 MB cap, 30 s timeout, at most 5 redirects, all of them `https`), then show a **preview** and ask `Import this? [y/N] `. Only `y` imports.
  - **A local file** behaves as today: no preview, no question.
  - **`--yes`** skips the question for both (for scripts). Without a console and without `--yes`, a URL import refuses with `Add --yes to import from a URL without a console.`
- **The preview** is computed from the downloaded JSON without changing anything, and lists:
  - each profile with what would happen to it: `create`, `skip (exists; --force updates it)` or `update`. It shows the provider (Login, Vertex AI `project` / `region`, API key or Claude token, the last two needing a secret afterwards), the environment variable **names only** (never values) and the start folder;
  - the folder mappings it would add, and the ones it would skip (already mapped elsewhere);
  - whether it carries auto-switch settings;
  - the source URL and the file's size.
- **GitHub links work as pasted:** `https://github.com/<o>/<r>/blob/<ref>/<path>` is fetched from `raw.githubusercontent.com`, and gist pages from their raw URL.
- **In the profile manager,** **File › Import…** gets **From a link…** next to **From a file…**. It shows the same preview in a dialog with **Import** and **Cancel**.
- The existing import rules are unchanged: secrets are never imported, `--force` semantics stay, mappings to folders already mapped elsewhere are skipped, and the trust warning stays in the docs.

- **Keys in the link work as-is,** for example `?key=…`, or an Azure Blob SAS link `?sv=…&sig=…`. Every place clauderoo shows or logs the link masks its query, as `https://host/path?…`: the preview's Source line, errors and `clauderoo.log`. Nothing about the link is saved.
- **A header key:**
  - `--header <name>` asks for the value at a hidden prompt, like `cr provider … apikey`.
  - `--header-env <name>=<ENVVAR>` reads the value from an environment variable instead, so it never appears in shell history.
  - Either one adds a single request header, such as `x-api-key` or `Authorization`, with an optional `Bearer ` prefix written as part of the value.
  - The header is sent **only to the link's original host**. It's dropped on any redirect to another host.
  - The value is never printed or logged.
  - Only one header is supported. Without a console, `--header` refuses and points to `--header-env`.
- **In the tray's From a link… dialog:** an optional **Header name** box and a masked **Header value** box. The value is never stored.

## Non-goals
- No sign-in flows: no OAuth, cookies or browser logins. Keys are only what the user passes in the link or in one header.
- Only one custom header per import.
- No `http://`, `file://` or other schemes.
- No auto-updating from a URL and no subscriptions. It's a one-time import.

## Anti-goals
- Importing from a link without the user seeing what it does, unless `--yes` was given.
- Printing environment variable **values** in the preview (they may be sensitive). Names only.
- Leaking a key:
  - a link's query string shown anywhere;
  - a header value printed, logged, saved, or sent to a host other than the link's own, including after a redirect.
- Leaving a half-applied import when the download fails or the file is invalid. Validate the whole file before touching config, as today's `Import` already does.

## Approaches
- **A. Download into memory, preview, then the existing `Import(json, force)` (picked).** One code path for files and URLs, and the preview is a dry run of the same parsing.
- B. Download to a temp file and reuse `ImportFile`. This leaves files behind and adds nothing.
- C. Only document "download it first". This doesn't remove the friction the user asked about.

## Design (calls made by Claude; open to correction)
- **Core.**
  - `ProfileTransfer.PreviewImport(string json)` returns an `ImportPreview` record with the per-profile actions, mapping adds and skips, and the auto-switch flag. It shares parsing and validation with `Import`, so a preview can never disagree with the import.
  - `ImportSource.Fetch(Uri, HttpMessageHandler?)` returns the text, enforcing https only, the 1 MB cap (also enforced while streaming), the 30 s timeout and https-only redirects. The handler can be injected for tests.
  - It sends `User-Agent: clauderoo/<version>` and no other identifying headers.
  - A friendly message for each failure: not https; HTTP status ("The link returned 404 Not Found."); too big; not JSON or not a clauderoo export (existing messages); network error ("Couldn't download …: <reason>").
- **Recognising a URL:** the argument starts with `https://` or `http://`. `http://` is refused with `Only https:// links are supported.`
- **The confirmation** reads from the same injectable console seam the CLI already uses for prompts.
- **The tray:** a small dialog with a URL box, then **Preview** (showing the preview text in a read-only box), then **Import**. It runs through the existing write gate, and the existing import summary message box shows the result.

## Left to the builder
- The exact preview layout (keep it compact; for example `+ work  Vertex AI  my-gcp-project / europe-west1  env: HTTPS_PROXY, ANTHROPIC_MODEL`).
- Tests:
  - query masking in the preview, errors and log;
  - the header being sent to the original host and dropped on a cross-host redirect;
  - `--header` hidden prompt and `--header-env`;
  - header values never in the output or log;
  - the https and redirect rules, the size cap while streaming, and the timeout, using a fake handler;
  - GitHub blob and gist rewriting;
  - preview create/skip/update with and without `--force`;
  - env values never printed;
  - confirmation yes, no and EOF;
  - `--yes`;
  - the non-console refusal;
  - local files unchanged;
  - the tray dialog's preview, cancel and import paths.
- Docs:
  - the `import` row in `docs/commands.md`, with examples for a plain link, an Azure SAS link and `--header-env`;
  - a warning that keys typed into a link land in shell history;
  - a line in the README's features if it fits;
  - CHANGELOG `[Unreleased]` › Added.
