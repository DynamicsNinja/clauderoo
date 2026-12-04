# Providers

How each profile signs in: a Claude login, Google Vertex AI, an Anthropic API key or a Claude token.

[← Back to README](../README.md)

**Contents:** [Choosing a provider](#choosing-a-provider) · [Setting up Vertex AI](#setting-up-vertex-ai) · [Check setup](#check-setup) · [Checking keys and tokens](#checking-keys-and-tokens) · [Profiles that own their settings.json](#profiles-that-own-their-settingsjson)

## Choosing a provider

Every profile except home can sign in its own way:

| Provider | How it signs in |
| --- | --- |
| **Claude login** (default) | The profile's own `/login`, stored in its own folder |
| **Google Vertex AI** | Your Google Cloud sign-in (Application Default Credentials) against a GCP project and region |
| **API key** | An Anthropic API key, stored encrypted for your Windows user with DPAPI and handed to Claude through `apiKeyHelper` |
| **Claude token** | A long-lived token from `claude setup-token`, stored encrypted with DPAPI and passed to Claude as `CLAUDE_CODE_OAUTH_TOKEN` when clauderoo starts the session. It never goes into `settings.json`, so a plain `claude` isn't signed in with it: start token profiles with `cr start` or from the tray |

The home profile always uses its own Claude login. If you have only Vertex AI, you don't need to sign it in: see [Only Vertex AI at work](../README.md#only-vertex-ai-at-work-no-claude-subscription).

You can pick the provider and edit environment variables in the main window (`cr manage`, or **Manage** in the tray flyout). From the command line:

```powershell
cr provider work vertex --project my-gcp-project --region us-east5 [--sonnet <model>] [--opus <model>] [--haiku <model>]
cr provider work apikey          # reads the key from stdin or prompts for it without showing it
cr provider work token           # the same, for a token from `claude setup-token`
cr provider work login
cr env work set HTTPS_PROXY=http://proxy:8080
cr env work unset HTTPS_PROXY
cr check work
```

The full options are in [Commands › Providers and environment](commands.md#providers-and-environment).

**Switching provider keeps the saved key or token.** Move a profile from API key or Claude token to another provider and its secret stays saved (encrypted, unused), so switching back doesn't mean pasting it again:

```powershell
cr provider work token           # with a token saved: "Token (Enter keeps the saved one, saved on 2026-03-01):"
cr provider work token --keep    # use the saved one without asking (for scripts; fails if none is saved)
cr provider work token --new     # always ask for a new one
cr forget work token             # delete the saved token (or `apikey`) for good
```

Piping a value in (`... | cr provider work apikey`) replaces the saved one; empty input keeps it. Only the provider in use counts: a kept secret isn't handed to Claude, `cr apikey` doesn't print a kept key, and `cr status` and `cr check` don't warn about a kept token's age. Removing a profile deletes its saved key and token, kept or not. In the main window, a saved key or token shows as "saved — leave empty to use it" when you pick its provider, and **Forget the saved key** (or token) deletes it.

If you accept a model update from inside Claude (for example, moving Opus to a newer version), clauderoo saves the new model to the profile. It isn't reverted on the next sync.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/main-vertex-dark.png">
    <img src="images/main-vertex.png" width="683" alt="The main window with a Google Vertex AI profile selected: provider, project and region on the Account tab, and the optional model names folded away">
  </picture><br>
  <em>A Vertex profile: project, region and models, a setup check, its folders and its own environment variables.</em>
</p>

## Setting up Vertex AI

1. Install the Google Cloud CLI: `winget install Google.CloudSDK`.
2. Sign in twice. The first sign-in is for gcloud, the second is the one Claude uses:
   ```powershell
   gcloud auth login
   gcloud auth application-default login
   ```
3. Ask your Google Cloud admin for the **project ID** and **region**, and check that the Claude models are enabled in Model Garden.
4. Create the profile and run the check:
   ```powershell
   cr add work
   cr provider work vertex --project <project-id> --region <region>
   cr check work
   ```

To hand a working Vertex profile to a colleague, see [Onboarding a colleague on Vertex](commands.md#export-and-import).

## Check setup

`cr check <vertex-profile>`, or the **Check setup** button on the Account tab, runs a read-only checklist and changes nothing:

1. gcloud is installed.
2. Google sign-in works for Claude. clauderoo gets an access token to prove it but never shows the token.
3. `GOOGLE_APPLICATION_CREDENTIALS` is not set. If it were, it would override your sign-in.
4. Your account has the `aiplatform.endpoints.predict` permission on the project.
5. There are no leftover provider variables (`ANTHROPIC_*`, `CLAUDE_CODE_*`, `CLOUD_ML_*`, `VERTEX_REGION_*`) in your user or machine environment.
6. Claude Code is installed.
7. Each configured model answers a tiny test prompt. This sends one short request per model.

The checks run in parallel and the list updates as each one finishes. Each line is marked ✓ ok, ⚠ warning, ✗ failed or – skipped, with a hint on how to fix it. The exit code is 1 only if something failed.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="images/check-setup-progress-dark.png">
    <img src="images/check-setup-progress.png" width="683" alt="Check setup running on the Account tab, with each check filling in as it finishes">
  </picture>
</p>

## Checking keys and tokens

Without `--live`, `cr check` (and **Check setup** on the Account tab) only says whether an API key or token is saved, and when it was saved. With `--live` (or **Include a live test** ticked next to **Check setup** on the Account tab, which shows the results as the same checklist):

- **API key:** one authenticated request to the Anthropic API's models list (`GET /v1/models`), with a 10-second timeout. It uses no quota. A profile that sets `ANTHROPIC_BASE_URL` is tested against that address; the key is only sent over `https` (or plain `http` to this computer).
- **Claude token:** a token from `claude setup-token` can only make model requests, so there's no free way to test it. clauderoo runs `claude -p` with the token, the Haiku model and a one-line prompt, which uses a few tokens of the account's quota.

The key or token is never printed, logged or included in `--json` output; error text is scrubbed of it. The live check runs `clauderoo check <name> --live --json` without a console window and shows its rows, so the tray app itself never decrypts the secret.

**Token expiry.** Claude tokens last one year. clauderoo records when each key and token was saved (in a small `.meta` file next to the encrypted secret; for secrets saved before this, the encrypted file's date is used). From 335 days after a token was saved, `cr status`, `cr check`, the tray's Problems list and the main window warn that it expires soon, and after a year that it has probably expired. Change the warning point with `"tokenWarnAfterDays": <days>` in `%USERPROFILE%\.clauderoo\config.json`. clauderoo can't read a token's real expiry date, so the date is counted from when you saved it in clauderoo.

## Profiles that own their settings.json

If a profile owns its `settings.json`, set the provider first. Then run `cr share <profile> settings.json` to move the profile onto the shared copy plus the provider overlay.

In an owned `settings.json`, the provider's settings replace any Vertex or API-key keys you wrote by hand, such as `CLAUDE_CODE_USE_VERTEX`, `ANTHROPIC_API_KEY` and `apiKeyHelper`. The first time that happens, clauderoo saves a `settings.json.bak-<timestamp>` copy.
