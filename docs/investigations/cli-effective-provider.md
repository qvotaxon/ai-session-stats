# Can the Claude and Copilot CLIs report their effective provider? (issue #124)

## Result

Neither CLI has a documented, non-interactive command that reports the effective provider, endpoint and model together with the sources of that configuration. Recommendation for both: **use a fallback**. Show the default service and say that the CLI's configuration was not checked. Evolve's present remark does this, and it stays. No command is approved for a real run. Claude Code has a documented partial signal: `claude auth status --text` shows an `API provider` line, documented for one provider only. No model or sources are documented for it, and it needs a real run before it can be used at all.

This is desk research only (phase 1). **No CLI was run**, not even a version or help command, and no model was called. No transcript, settings file, credential file or environment variable was read. The issue lists no approved command, so every command below is `not run: awaiting owner approval`.

## How to read this document

- **[documented]**: an official vendor page says it. The link is given; every page was read on 2026-12-27.
- **[code]**: read from this repository on `main` at commit `b78ac18`, on 2026-12-27, and compared the same day with `main` at `4b93b4f`. Of the files named, only `ProcessRunner.cs` changed: it can now start a process without capturing its output. What is said here about the environment still holds, and Evolve's files are unchanged.
- **[unknown]**: the pages read do not say. Only a real run, or a vendor statement, can settle it.

"Not found" means not found in the pages listed under [Sources](#sources). It does not prove that a command or field does not exist. Vendor pages change often and describe the newest CLI version, which may differ from the installed one.

## What the app does today

- Evolve starts the chosen CLI and writes the digest to its standard input [code: `apps/backend/src/Infrastructure/Sessions/SkillAnalyzer.cs`].
- Claude Code gets `-p`, `--output-format json`, `--tools ""`, `--strict-mcp-config`, `--no-session-persistence` and `--settings` with `disableAllHooks`, `cleanupPeriodDays` and one `env` entry that turns attachments off. It gets no `--model` and no `--setting-sources` [code: `SkillAnalyzer.cs`, `ClaudeRunSettings.cs`].
- Copilot CLI gets the shared lockdown arguments and a session id. It gets no `--model` [code: `SkillAnalyzer.cs`, `CopilotLockdown.cs`].
- The CLI starts in a folder that must be empty, so no project settings file lies in that folder [code: `SkillAnalyzer.cs`].
- The CLI inherits the environment of the app process. The app sets `CLAUDE_CONFIG_DIR` or `COPILOT_HOME` when one is configured, and for Copilot removes a fixed list of variables. Authentication, host, model and provider variables stay [code: `ProcessRunner.cs`, `CopilotLockdown.cs`].
- The app reads and records no provider, endpoint or model for this run [code: `SkillAnalyzer.cs`].
- The consent area says that the destination depends on the CLI's configuration, names the default service, and says "Session Insights does not check that configuration." [code: `apps/frontend/src/pages/EvolvePage.tsx`].

It follows that a check is only meaningful when it runs with the same executable, environment, home folder and working folder as the analysis. What a developer sees in their own terminal can differ.

## Copilot CLI

### Commands checked

| Command | What the documentation says | Reports the effective provider? | Run |
| --- | --- | --- | --- |
| `copilot config --list --json` | Reads Copilot settings non-interactively from the settings file of one scope (user by default); secret values are redacted [documented: [command reference][cp-ref]] | No. It covers settings files, not `providers.json` or environment variables [documented: [command reference][cp-ref]]. A `model` value there is a setting, not necessarily the model used | not run: awaiting owner approval |
| `copilot help providers` | A help topic [documented: [command reference][cp-ref]] | [unknown]. Nothing says it shows the active configuration | not run: awaiting owner approval |
| `copilot help config`, `copilot help environment` | Help on settings and variables [documented: [command reference][cp-ref]] | Not documented to | not run: awaiting owner approval |
| `copilot mcp list --json` | Lists configured MCP servers by source, including plugin servers [documented: [command reference][cp-ref]] | No. It is about MCP servers. It shows a connection status for sandboxed local servers [documented: [command reference][cp-ref]], so whether it starts or contacts servers is [unknown]. Do not use it | not run: awaiting owner approval |
| `copilot plugin list --json` | The app already runs it for the harness inventory [code: `HarnessInventory.cs`] | No. It is about plugins | not run: awaiting owner approval |
| `/model`, `/env`, `/settings` | Slash commands of an interactive session [documented: [command reference][cp-ref]] | Excluded: the issue forbids interactive commands | not run: awaiting owner approval |

### Where the provider can come from

- The user's own provider (BYOK) is defined in `providers.json` in the Copilot home, or in the file named by `COPILOT_PROVIDERS_CONFIG`. API keys, bearer tokens and header values in that file are plain text [documented: [configuration directory][cp-dir]]. It is therefore a credential file, and reading it is out of scope.
- The older `COPILOT_PROVIDER_*` variables also configure a provider [documented: [configuration directory][cp-dir]].
- The two vendor pages do not agree on precedence. The configuration directory page says a `providers.json` that declares a provider or model takes precedence over those variables [documented: [configuration directory][cp-dir]]. The troubleshooting text of the how-to says an explicitly selected file wins over them, but they win over the default `providers.json` [documented: [adding models][cp-add]]. Which one holds is [unknown].
- Models from `providers.json` appear in the model picker next to the GitHub models [documented: [adding models][cp-add]]. So the presence of a provider does not by itself show where a request goes; the selected model does.
- Models that an organization or enterprise adds centrally are served through GitHub's Copilot API, while user-configured BYOK sends requests directly to the provider [documented: [bring your own key][cp-byok]].

### The five questions

1. **A command that reports provider, endpoint, model and sources?** None found [documented commands above; absence is bounded by the pages read].
2. **Non-interactive, no model call, no side effects?** `copilot config` is documented as non-interactive [documented: [command reference][cp-ref]]. Whether it makes no network call, asks for no login and writes no file is [unknown]. The CLI has automatic updates, which `--no-auto-update` or `COPILOT_AUTO_UPDATE=false` turns off [documented: [command reference][cp-ref]]; whether a `config` call can start one is [unknown].
3. **Secrets in the output?** `copilot config` is documented to redact secret values [documented: [command reference][cp-ref]]. How complete that is, and whether the listing holds names, URLs with credentials or local paths, is [unknown]. Whether `copilot mcp list --json` shows header or environment values is [unknown].
4. **If no command exists** (the case here): show the default (GitHub's Copilot service) with a statement that the configuration was not checked. Learning more would need `providers.json` or environment variables, which the issue puts out of scope.
5. **Plugin servers, hooks, MCP servers, managed policy?** No command reports a provider, so none covers these.
   - Plugin and MCP servers can be listed (`copilot mcp list`, side effects [unknown]), hooks and plugins can be viewed interactively (`/env`) [documented: [command reference][cp-ref]]. A list of them does not say where they send data. Whether a plugin, hook or MCP server can change the model provider is [unknown].
   - Managed settings come from the device (MDM or a system file) and from the server, and are applied per key [documented: [configuration directory][cp-dir]]. They can set a default `model` and managed telemetry export [documented: [configuration directory][cp-dir], [managed settings][cp-managed]]. The supported MDM key list has no key that sets a provider, but policy can restrict one: with `forceLoginOrgs` set, BYOK and API-key authentication is refused [documented: [configuration directory][cp-dir]]. `copilot config` reads the user, repository or local settings file, so it is not documented to reflect managed policy [documented: [command reference][cp-ref]].

### Sample output

not run: awaiting owner approval

### Recommendation

**Use a fallback.** Do not call `copilot config`: it cannot tell where requests go, and showing its `model` value as the destination's model could be wrong.

## Claude Code

### Commands checked

| Command | What the documentation says | Reports the effective provider? | Run |
| --- | --- | --- | --- |
| `claude auth status` | Prints authentication status as JSON; exit code 0 when logged in, 1 when not. `authMethod` is `none`, `claude.ai`, `oauth_token`, `api_key`, `api_key_helper` or `third_party`; `configDirectory` names the configuration folder (v2.1.268 or later); `loginExpiresAt` gives a stored login's latest expected end date, or `null` (v2.1.318 or later) [documented: [CLI reference][cc-cli]] | Partly at most: no endpoint, model or sources. No documented JSON field names the provider | not run: awaiting owner approval |
| `claude auth status --text` | The same status for people to read [documented: [CLI reference][cc-cli]]. A vendor setup page says to confirm that its `API provider` line contains `on Google Cloud` [documented: [Claude models on Google Cloud][cc-gcloud]] | The provider, documented for that one only. What the line says for other providers, a gateway or the default is [unknown]. No model or sources are documented | not run: awaiting owner approval |
| `claude doctor` | Read-only installation and settings diagnostics without starting a session [documented: [CLI reference][cc-cli]]. Lists dropped managed settings and a skipped server-managed settings fetch with its cause [documented: [managed settings][cc-managed], [server-managed settings][cc-server]] | Not documented to report provider or endpoint. The output is text for people | not run: awaiting owner approval |
| `claude mcp list` | Lists MCP servers with a health status, that is, it connects to them [documented: [MCP][cc-mcp]] | No, and it contacts other hosts. Do not use it | not run: awaiting owner approval |
| `/status` | Interactive view with version, model, account and connectivity; shows `Anthropic base URL` when a gateway is set, and the active setting sources [documented: [commands][cc-commands], [gateway][cc-gateway], [settings][cc-settings]] | Yes for much of it, but interactive. Excluded by the issue | not run: awaiting owner approval |
| `-p` with `system/init` output | Reports session metadata including the model [documented: [headless][cc-headless]] | Excluded: it sends a prompt | not run: awaiting owner approval |

### Where the provider can come from

- Cloud providers are selected with variables such as `CLAUDE_CODE_USE_BEDROCK`, `CLAUDE_CODE_USE_VERTEX` and `CLAUDE_CODE_USE_FOUNDRY`; other endpoints with `ANTHROPIC_BASE_URL` and the provider-specific base URL variables [documented: [environment variables][cc-env]].
- These can also be set in the `env` block of a settings file, where the settings value wins over a shell export [documented: [gateway][cc-gateway]].
- Settings have levels: managed, command line (`--settings`), project local, shared project, user [documented: [settings][cc-settings]]. Evolve passes `--settings`, but sets no provider there [code].
- The model can come from `--model`, `ANTHROPIC_MODEL` or the `model` setting, among others [documented: [model configuration][cc-model]].
- A host that embeds Claude Code can set `CLAUDE_CODE_PROVIDER_MANAGED_BY_HOST`, after which provider, endpoint and authentication variables in settings files are ignored [documented: [environment variables][cc-env]].

### The five questions

1. **A command that reports provider, endpoint, model and sources?** None found that reports all of them. `claude auth status --text` has an `API provider` line, documented only for Claude models on Google Cloud [documented: [Claude models on Google Cloud][cc-gcloud]]; its other values are [unknown]. The JSON form has `authMethod`, where `third_party` indicates a third-party provider. Which configurations produce it is [unknown]; in particular whether a gateway set with `ANTHROPIC_BASE_URL` and a key or token does. So another value does **not** prove that requests go to Anthropic.
2. **Non-interactive, no model call, no side effects?** `auth status` and `doctor` are terminal commands; `doctor` is documented as read-only and as starting no session [documented: [CLI reference][cc-cli]]. `auth status` is not free of side effects. It creates `~/.claude.json` when that file is missing [documented: [the .claude directory][cc-dir]]. The changelog describes fixes for a token refresh that the command did not finish saving, so it can refresh a login, which means a network call and a write [documented: [changelog][cc-changelog]]. Whether it runs an `apiKeyHelper` script is [unknown]. A model call is not documented for `auth status` or `doctor`.
3. **Secrets in the output?** The documented fields of `auth status` are not secrets. The full list of JSON fields and of `--text` lines is [unknown]; it may hold account data such as an email address or organization, which is personal data the app does not need. If it is ever used, the app may keep only the provider or `authMethod` value and must discard the rest without logging, storing or showing it.
4. **If no command answers it:** show the default (Anthropic's service) with a statement that the configuration was not checked.
5. **Plugin servers, hooks, MCP servers, managed policy?**
   - `auth status` is not documented to cover plugins, hooks or MCP servers. Whether any of these can change the model endpoint of a run is [unknown]. Evolve's run turns off tools and MCP servers and passes `disableAllHooks` [code]; that setting at a lower level does not disable hooks that managed settings configure [documented: [hooks][cc-hooks]].
   - Managed settings rank above every other level, apart from documented exceptions [documented: [managed settings][cc-managed]]. They are reported by `/status` (interactive) and in part by `claude doctor`, not by any documented field of `auth status`.
   - The managed setting `allowedProviders` (v2.1.285 or later) lists the providers a machine may use, and a session on another provider is refused; it limits the choice and does not report which provider is used [documented: [settings reference][cc-settings-ref]].
   - Server-managed settings are skipped when a third-party provider or a non-default `ANTHROPIC_BASE_URL` is configured [documented: [server-managed settings][cc-server]].

### Sample output

not run: awaiting owner approval

### Recommendation

**Use a fallback.** Do not call `claude auth status` in a first version: its `API provider` line is documented for one provider only, it can write files and refresh a login, and its output may hold account data. It can be looked at again after a phase 2 run.

## Proposed UI text

The form "Evolve will send your session digest to: <provider host>, model <name>, configured via <source name>." cannot be filled from what either CLI documents, so it is not proposed.

Where the provider cannot be determined (today: always), Evolve's present remark stays, unchanged [code: `EvolvePage.tsx`]:

- Claude Code: "Where the requests go depends on how the Claude Code CLI is configured. By default it sends them to Anthropic's service, but you or your organization can configure it to use another AI provider. Session Insights does not check that configuration."
- Copilot CLI: "Where the requests go depends on how the GitHub Copilot CLI is configured. By default it sends them to GitHub's Copilot service, but you or your organization can configure it to use another AI provider. Session Insights does not check that configuration."

It says "does not check", which is exact, since the app makes no check.

One further message is possible, and it is not in use because no run is approved. If a later run shows what the `API provider` line or `third_party` says: "Your Claude Code CLI reports that it does not use the default connection to Anthropic." Whether that message could also name the provider depends on the values the run shows. There is no opposite message: no result may be shown as confirming the default.

Nothing is added to the settings page, and no reported provider value to reports (#57). The report panel already has its own remark of this kind [code: `apps/frontend/src/features/reports/components/ReportPanel.tsx`].

## What only a real run could settle

No command is approved. These candidates are kept for a later decision; listing them here approves nothing, and approval is given only in the issue body.

| Command | Question it could settle |
| --- | --- |
| `claude auth status` | Its full field list; whether a gateway or cloud provider gives `third_party`; personal data in the output; which files it writes. It can refresh a login and write files |
| `claude auth status --text` | What the `API provider` line says for each setup; personal data in the output; which files it writes. It can refresh a login and write files |
| `claude doctor` | Whether the output names a provider or endpoint; file writes |
| `copilot config --list --json` | Which provider or model settings appear; redaction; file writes; whether it updates the CLI or asks for a login |
| `copilot help providers` | Whether it is static help or shows the active provider |

One machine shows one configuration. It cannot show how the output looks with a gateway, BYOK or managed policy unless those are present, and the issue forbids changing the configuration. A network capture would be needed to prove that a command sends nothing; the home-folder listing of the issue only shows writes there.

Also still open: the precedence between `providers.json` and the `COPILOT_PROVIDER_*` variables, and whether plugins, hooks or MCP servers can change either CLI's model endpoint.

## Proposed follow-up implementation issue (not filed)

The present remark stays, so no change of wording is proposed. What is left is small: Evolve's page test checks that the remark names the default service and that another provider can be configured, but not that the app says it does not check [code: `apps/frontend/src/pages/EvolvePage.test.tsx`].

**Title:** test: pin the sentence in Evolve that says the provider is not checked

**Scope:** Add that assertion to the Evolve page test, for both CLIs. No change to the app, its text or its behaviour.

**Acceptance criteria:**

- The test fails when "Session Insights does not check that configuration." is removed from the remark.
- It covers the Claude Code and the Copilot CLI choice.
- No file outside the frontend tests changes.

**Privacy and security review needed:** none beyond the normal review. The test keeps a transparency statement (GDPR) from disappearing unnoticed, and no data is processed.

## Sources

All read on 2026-12-27.

- [Copilot CLI command reference][cp-ref]
- [Copilot CLI configuration directory][cp-dir]
- [Adding LLM models to Copilot CLI][cp-add]
- [Bring your own key for Copilot][cp-byok]
- [Enterprise managed settings][cp-managed]
- [Claude Code CLI reference][cc-cli]
- [Claude Code commands][cc-commands]
- [Claude Code settings][cc-settings]
- [Claude Code environment variables][cc-env]
- [Claude Code model configuration][cc-model]
- [Connect Claude Code to an LLM gateway][cc-gateway]
- [Claude Code managed settings][cc-managed]
- [Claude Code server-managed settings][cc-server]
- [Claude Code MCP][cc-mcp]
- [Claude Code hooks][cc-hooks]
- [Claude Code headless mode][cc-headless]
- [Claude Code settings reference][cc-settings-ref]
- [The .claude directory][cc-dir]
- [Claude Code changelog][cc-changelog]
- [Claude models on Google Cloud (Anthropic managed)][cc-gcloud]

[cp-ref]: https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-command-reference
[cp-dir]: https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-config-dir-reference
[cp-add]: https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-llm-models
[cp-byok]: https://docs.github.com/en/copilot/concepts/models/bring-your-own-key
[cp-managed]: https://docs.github.com/en/copilot/reference/enterprise-administrators/enterprise-managed-settings
[cc-cli]: https://code.claude.com/docs/en/cli-reference
[cc-commands]: https://code.claude.com/docs/en/commands
[cc-settings]: https://code.claude.com/docs/en/settings
[cc-env]: https://code.claude.com/docs/en/env-vars
[cc-model]: https://code.claude.com/docs/en/model-config
[cc-gateway]: https://code.claude.com/docs/en/llm-gateway-connect
[cc-managed]: https://code.claude.com/docs/en/managed-settings
[cc-server]: https://code.claude.com/docs/en/server-managed-settings
[cc-mcp]: https://code.claude.com/docs/en/mcp
[cc-hooks]: https://code.claude.com/docs/en/hooks
[cc-headless]: https://code.claude.com/docs/en/headless
[cc-settings-ref]: https://code.claude.com/docs/en/settings-reference
[cc-dir]: https://code.claude.com/docs/en/claude-directory
[cc-changelog]: https://code.claude.com/docs/en/changelog
[cc-gcloud]: https://code.claude.com/docs/en/claude-models-on-google-cloud-anthropic-managed
