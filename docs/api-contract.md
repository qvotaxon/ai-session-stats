# Session Insights API contract (v1)

Single source of truth shared by `apps/backend` and `apps/frontend`. JSON is camelCase. Timestamps are ISO-8601 UTC.
Errors are RFC 9457 ProblemDetails. The service listens on `http://127.0.0.1:5180`.

## Security

- Bind to loopback only. Reject (403) any request whose `Host` is not `localhost`/`127.0.0.1`/`[::1]` (with the port), or whose `Origin` (if present) is not one of those hosts.
- Every `/api/**` request needs header `X-Session-Insights-Token: <token>`; missing or wrong is 401. `/health`, `/startup`, and `/version` are anonymous and return no session data.
- Every answer under `/api` carries `Cache-Control: no-store`, errors included, so the browser does not keep it on disk. The path is matched without regard to case.
- Token: random, generated on first run, stored in `%LOCALAPPDATA%\SessionInsights\token` (user-only ACL). The served `index.html` does not carry the token. The user's own launchers (the Start Menu shortcut and the tray) read the token file and open the dashboard at `http://127.0.0.1:<port>` with the token in the URL fragment; the SPA keeps it in `sessionStorage` for the tab, removes the fragment and sends the header. A new token is issued once, on the first server start after this update. In Vite dev, the proxy reads the same file and adds the header.
- No raw prompt, response, tool arguments or tool output is ever returned. Only metrics, names and counts. The session `title` is truncated to 120 chars. The one exception is `recap` (detail only): the CLI's own summary of the session (Claude `away_summary`, Copilot compaction `<overview>`), truncated to 2000 chars, `null` when the CLI never wrote one.

## Report forks must never appear as sessions

A forked Claude session created by a report run is an implementation detail, not a user session. It must never be listed, counted, fetched via `/api/v1/sessions/{id}` (404), or itself be reportable; otherwise every report would spawn another listed session that can spawn more.

Exclusion is layered, all three required:
1. On run start, the backend records the fork's session id in the run metadata (`forkedSessionId`) once it is known (parse it from the CLI's `--output-format json` result `session_id`, or diff the session files created during the run) and adds it to a persisted exclusion set `%LOCALAPPDATA%\SessionInsights\excluded-sessions.json`.
2. Heuristic fallback: a session whose first user message equals the fixed report prompt (`Give me a session report in markdown format`) and which was not started by a user in the interactive client is excluded (for Claude: a session file that is a fork or has the report prompt as its first user message).
3. Race safety: the index ignores any new session file that appears while a report run is active until its origin is resolved by (1) or (2).

Copilot runs resume in place (no new session), and the report turn is excluded from that session's metrics.

## Endpoints

### GET /api/v1/evolve/projects
Returns `[{ "id": "opaque string", "name": "string", "sessionCount": 0 }]` from the same
listable session index. Project identity is the recorded working directory, not the display
name; the directory itself is not returned.

### POST /api/v1/evolve/analysis
The JSON body must include exactly one of `sessionId` or `projectId`, `cli` (`claude` or
`copilot`), and `consent: true`. Optional `from` and `to` are ISO-8601 timestamps with offsets
(inclusive). These filter request timestamps, not session dates; untimestamped requests only
participate in unbounded analyses. The service runs the selected locally installed CLI without
project access or tools, in a temporary working directory. The CLI may send prompts to the AI
provider it is configured to use, which Session Insights does not check. Session Insights itself does not call an AI web API. Missing consent or
invalid filters return 400; unknown scopes return 404; a missing CLI returns 422.

```json
{
  "sessionsScanned": 2,
  "requestsAnalyzed": 18,
  "sampled": false,
  "savedCopyMayRemain": false,
  "opportunities": [{
    "id": "release-notes-12345678", "title": "Release notes", "outline": "string",
    "instructions": "Markdown skill instructions",
    "occurrences": 2, "sessionCount": 2,
    "evidence": [{ "sessionId": "string", "title": "string", "occurrences": 1 }],
    "singleSession": false, "generalised": true
  }]
}
```

`savedCopyMayRemain` is `true` when the copy that Copilot CLI saved of the run could not be confirmed as deleted. A 422 of a
run that was started carries the same extension, and leaves it out when it is not `true`.

The analysis samples up to 60 requests, preferring the most recent, and returns generated
skills supported by at least two sampled requests. With `projectId` those requests must come from at
least two sessions; the server drops any other skill. When the sampled requests of a project all come from
one session, nothing is sent and `requestsAnalyzed` is 0. With fewer than two requests nothing is sent in either
scope, so a `requestsAnalyzed` below 2 always means that no CLI was started. With `sessionId` one session is enough, and
every skill then has `singleSession: true`. `generalised` is `false` when the title, outline or
instructions hold the name of the project folder, or a word of 6 or more characters from the title of
an analyzed session that is not a common English word; the skill is kept, and the check is a hint, not
proof. The CLI gets a key per session (`S1`, `S2`), numbered per analysis; the server adds no session ID
or title. Evidence includes up to five supporting
sessions per skill; totals cover all supporting requests. Prompt text is read from existing
local session logs and held in memory for analysis; it is not stored by Session Insights and not
returned as such by the API, but the session titles the API returns as evidence can contain the
first message of an untitled session. Only after explicit user consent is it passed to the selected
CLI, which may persist its own session history and may send prompts to the AI provider it is
configured to use.

### GET /health
`200 {"status":"Healthy"}`

### GET /startup
`200 {"status":"starting"}` while restoring report history and indexing sessions, then
`200 {"status":"ready"}`. Initialization failures return `{"status":"failed"}` and are
logged; initialization retries on the index refresh interval. Responses are not cached.
When a configured folder option or an inherited folder variable is refused at start (see "The four folder options" below), the answer is
`200 {"status":"configuration-error","refused":[{"option":"ClaudeRoot","reason":"outside-profile"}]}`. `option` is one of
`ClaudeRoot`, `CopilotRoot`, `ClaudeConfigDir`, `CopilotHome`, `CLAUDE_CONFIG_DIR` and `COPILOT_HOME`; `reason` is one of `not-fully-qualified`, `not-local`,
`outside-profile`, `other-owner` and `owner-unknown`. The body never holds the configured or inherited value, a path, a SID or a user name.
In that state `/health` still answers `200`, every `/api/**` request answers `404`, and there is no token.
The web server and static frontend are available during initialization. Authenticated
`/api/**` requests return 503 with `Retry-After: 1` until ready. `/health` remains a
liveness check, not an initialization check.

### GET /version
`200 {"version":"1.2.3"}` (the installed application version, without a `v` prefix or build metadata). Preview installs return the upcoming version with a `-preview` suffix, for example `1.2.3-preview`.

### GET /update-status and POST /update-status/check
Anonymous endpoints for the tray ([ADR-0024](adr/0024-check-for-updates-in-the-server-and-start-them-from-the-dashboard-or-the-tray.md)).
They sit outside `/api`, so they need no token, and the Host and Origin checks apply: a wrong Host, a foreign `Origin`
and `Origin: null` get `403`. Responses carry `Cache-Control: no-store`. There is no CORS: a preflight gets no
`Access-Control-*` header.

- `GET /update-status` returns `200 {"currentVersion","latestVersion","latestTag","available","error"}`. `error` is a
  fixed code: `none`, `not-checked`, `rate-limited`, `not-ready`, `unreachable`, `invalid-release` or `source-install`.
  It returns no check time, token, session data, path or response text, and has no side effects: it never asks GitHub.
- `POST /update-status/check` needs the header `X-Session-Insights-Client: tray` (else `400`) and no body (a body gives
  `400`; a missing or zero `Content-Length` is accepted, and no content type is needed). It runs a live check and
  returns the same fields plus `fresh`, still without a check time. It never causes a GitHub call within 15 minutes of
  the last completed attempt; then `fresh` is `false`. On a source install it makes no GitHub call.

### GET /api/v1/sessions
Query: `page` (default 1), `pageSize` (default 25, max 100), `source` (`copilot`|`claude`, optional), `search` (matches title/project/id, optional), `sort` (`lastActivityAt`|`startedAt`|`totalTokens`|`toolCallCount`|`durationSeconds`, default `lastActivityAt`, so a continued old session moves to the top), `direction` (`asc`|`desc`, default `desc`).

```json
{ "items": [SessionSummary], "page": 1, "pageSize": 25, "totalCount": 137, "totalPages": 6 }
```

SessionSummary:
```json
{
  "id": "string", "source": "copilot|claude", "title": "string", "project": "string|null",
  "startedAt": "iso", "lastActivityAt": "iso", "endedAt": "iso|null", "durationSeconds": 0,
  "models": ["string"], "totalTokens": 0, "toolCallCount": 0, "hookCount": 0,
  "guardCount": 0, "subagentCount": 0, "latestReportStatus": "queued|running|succeeded|failed|cancelled|null"
}
```

### GET /api/v1/claude/allowance

Returns the most recent Claude Code status-line limits saved locally by
`claude-statusline.ps1`. The script saves only `usedPercentage`, `resetsAt`, and `updatedAt`
to `%LOCALAPPDATA%\SessionInsights\claude-allowance.json`. Values older than 15 minutes
have status `stale`; missing data is `unavailable`. Only subscription windows that Claude
Code reports are included; API credit balances are not available through this integration.
The response is `Cache-Control: no-store`.

```json
{
  "status": "available|stale|unavailable|error",
  "updatedAt": "iso|null",
  "fiveHour": { "usedPercentage": 25, "resetsAt": "iso|null" },
  "sevenDay": null,
  "message": "string|null"
}
```

### GET, POST, DELETE /api/v1/claude/protection

The opt-in "protect Claude Code settings", for installed copies only. It adds `Edit` deny rules to
`permissions.deny` in the user's own Claude Code `settings.json` for the install's `app` folder, its
sibling `tools` folder and the settings file itself, in the form Claude Code documents for Windows
(`Edit(//c/Users/x/.../app/**)`). Never `Write(...)`: it does not match. The rules are not a security
boundary for shell commands. All three methods need the API token and are `Cache-Control: no-store`.

- `GET` returns the state, the exact rules and the ones still missing, and writes nothing.
- `POST` adds the rules that are missing. `DELETE` removes exactly those rules and nothing else; it
  also removes a `deny` list or `permissions` object that is left empty. Neither takes a body, a path
  or a rule: the server derives them from its own install layout and the resolved settings file.
- `DELETE` is refused (`422`) in the `partial` state: a rule the user wrote before the opt-in is the
  same string as one added here, so removing would delete it. Completing the set with `POST` first
  makes the removal unambiguous.
- A folder or the settings file that is, or sits under, a junction or symbolic link makes the state
  `unavailable`: Claude Code applies deny rules through links on macOS and Linux only, so a rule for
  the link path would not protect the real files.
- The uninstaller removes the rules too, through the one-shot mode `SessionInsights.Web.exe
  --remove-claude-protection` (no web host). It removes whichever of the exact rules are present
  (also when only some are), writes nothing if the file is unreadable or invalid, and exits with
  `0` done or nothing to do, `1` not changed (unreadable or invalid file), `2` the file changed
  meanwhile, `3` unexpected. `uninstall-task.ps1` runs it by default, so the uninstall command
  that Setup recorded at install time (which has no switch, and which the tray updater never
  refreshes) removes the rules. Every caller that is not an uninstall (Setup over an existing
  install, `update.ps1`) passes `-KeepClaudeProtection`, and the tray updater does not run
  `uninstall-task.ps1` at all. Any outcome other than `0` (also a missing exe, or a removal script
  that is missing or fails) makes `uninstall-task.ps1` show a message box after the uninstall that
  tells the user to remove the rules with `/permissions`. It names no path or rule, is shown by a
  separate process that nobody waits for (so a silent uninstall never blocks), and leaves no file;
  the uninstall log goes with the data folder.
- The file is parsed strictly (no comments, trailing commas or duplicate keys), changed through
  `System.Text.Json` nodes and swapped in atomically from a temp file in the same folder, after
  checking that it still has the content that was read. The formatting of the file may change. No
  backup copy is made. A missing file is created with only the rules; removing them leaves `{}`.
- Errors: `422` when the copy is not installed, a path cannot be written as a rule (network path, no
  drive letter, or one of `[ ] * ? { } ! ( )`), or the file is unreadable or invalid; `409` with code
  `settings-changed` when the file changed meanwhile. Nothing is written in either case.
- A second one-shot mode, `SessionInsights.Web.exe --remove-own-data` (issue #597, no web host, no
  logger), removes the files Session Insights made in a data root the user configured: the files it
  knows by their whole name and, where another tool could use the name, by their content. It never
  deletes the folder itself, follows no link below it, and does nothing for the default folder. It
  prints one line of ASCII JSON, `{"result":"...","folder":"...","left":["..."]}`: `result` is
  `notConfigured` (`folder` is `null`), `removed`, `incomplete` (`left` names what stayed, relative
  to the folder) or `unreachable`. It exits with `0` nothing to do or all removed, `1` something
  stayed or the folder was not reachable, `3` unexpected, with the line
  `{"result":"unexpected","error":"<exception type>"}`. It runs before the own-folder check of the
  source folders, so a refused one does not stop it. `uninstall-task.ps1` calls it as its
  last step, on its own, with the install folder as working folder and a limit of 60 seconds, only
  when the script is the installed copy and `-KeepClaudeProtection` is not passed; also when an
  earlier step threw. When something stayed or the folder was not reachable, a message box names the
  folder and at most 20 names. Without a usable line (a missing exe, another exit code, a timeout)
  a general message box says that files can still be there. The uninstall log gets the result and a
  count, no name and no path.

```json
{
  "state": "enabled|partial|disabled|unavailable",
  "reason": "string|null",
  "rules": ["Edit(//c/Users/example/AppData/Local/SessionInsights/app/**)"],
  "missing": ["Edit(//c/Users/example/AppData/Local/SessionInsights/app/**)"]
}
```

### GET /api/v1/claude/statusline

Drift check of the status line integration, for installed copies only (the server runs from the
`app` folder of its data root, the layout of ADR-0004). It compares the SHA-256 of the installed
`claude-statusline.ps1` with the hash computed at build time from the script that ships, and the
`statusLine` key of the user's own Claude Code `settings.json` with the command the README
documents. The comparison is exact: `type` must be `command` and `command` must equal
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<installed script>"`, ignoring only letter
case. Only the `statusLine` key is read; nothing from the file is stored or logged. The check also
runs once at startup and logs only the status value. The response is `Cache-Control: no-store`.

```json
{
  "status": "ok|scriptChanged|statusLineMissing|statusLineDifferent|settingsUnreadable|notInstalled",
  "message": "string|null"
}
```

`message` says what differs, without a path or the command. A copy that is not installed reads
nothing and reports `notInstalled`. A missing settings file is `statusLineMissing`; a file that is
locked, not valid JSON or not an object is `settingsUnreadable`; a script that is missing,
unreadable or different is `scriptChanged`, which is reported before the settings are read.

### GET /api/v1/sessions/{id}
404 if unknown or excluded. SessionDetail = SessionSummary plus:
```json
{
  "recap": "string|null", "recapAt": "iso|null",
  "tokens": { "input":0,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0,"total":0 },
  "tokensByModel": [{ "model":"","requests":0,"input":0,"output":0,"cacheRead":0,"cacheWrite":0,"reasoning":0 }],
  "toolCalls": { "total":0,"succeeded":0,"failed":0,
    "byTool": [{ "name":"","count":0,"failed":0,"avgDurationMs":0,"totalDurationMs":0 }] },
  "hooks": { "total":0,"failed":0,
    "byType": [{ "type":"","count":0,"failed":0,"avgDurationMs":0 }] },
  "guards": { "total":0,"blockedHooks":0,"permissionDenials":0,"hookFailures":0,
    "items": [{ "kind":"blockedHook|permissionDenial|hookFailure","name":"","count":0 }],
    "permissionDenialsByDecider": { "person":0,"automatic":0,"notRecorded":0 } },
  "subagents": { "total":0, "byType": [{ "name":"","count":0 }] },
  "skills": [{ "name":"","count":0 }],
  "turns": { "user":0, "assistant":0, "interruptions":0, "subagentAssistant":0 },
  "api": { "requestCount":0, "totalApiDurationMs":0 },
  "cost": { "premiumRequests": 0, "nanoAiu": 0 },
  "codeChanges": { "linesAdded":0, "linesRemoved":0, "filesModified":0 },
  "timeline": [{ "bucketStart":"iso","toolCalls":0,"hooks":0,"guards":0,"tokens":0 }],
  "notes": ["string"]
}
```
`turns.subagentAssistant` is an additive integer for both CLIs: the assistant turns taken by subagents, next to the main agent's `turns.assistant`, which does not change (`0` means none; the frontend schema reads an absent field, as in an older payload, as `null` and shows "not available"). See [metrics.md](metrics.md#subagent-assistant-turns).

`guards.permissionDenialsByDecider` splits the Copilot permission denials by who decided: `person`, `automatic` and `notRecorded` add up to `permissionDenials`. It is `null` (or absent) for Claude, where who decided is not available. The split never changes `permissionDenials`. What each part means is defined in [metrics.md](metrics.md#permission-denials).

`hooks.total` and `byType[].count` are recorded hook runs. `hooks.failed` and `byType[].failed` leave out a Claude hook recorded as blocking an action or stopping the turn, which is in `guards` as `blockedHook`. See [metrics.md](metrics.md#hook-runs-and-hook-failures).

`cost` and `codeChanges` are `null` when the CLI does not expose them. `timeline` has at most 60 equal-width buckets spanning the session. `notes` lists human-readable "not available for this CLI" remarks. Report turns are excluded from the user turn, assistant turn, token, request, tool call, hook, guard, subagent, skill and interruption counts, for both CLIs. Both CLIs decide a tool call by the start of the call. They differ in three ways (see [metrics.md](metrics.md#assistant-turns)): a Claude slash command leaves the report turn open while a Copilot `/command` message ends it; a Claude subagent row belongs to the report turn when its timestamp lies in the time window of the turn, where Copilot decides by the order of events; and a Claude hook is decided by its attachment row, where Copilot decides by the start of the hook. API duration is not filtered for Claude (the cumulative `totalAPIDuration`, which includes the report turn); for Copilot it is the cumulative shutdown total, which may include report turns, plus the durations of later usage records outside a report turn. What counts as a user turn, an assistant turn (main agent only), an interruption, a permission denial and an input token is defined in [metrics.md](metrics.md#session-counts).

SessionDetail also includes `harness`:
```json
{
  "observations": [
    { "at":"iso|null", "kind":"activation|invocation", "version":"string|null",
      "evidence":"contract|hookPath|invocation|unknown|conflicting", "cliVersion":"string|null" }
  ],
  "activity": [
    { "version":"string|null", "cliVersion":"string|null",
      "toolCalls":0, "toolFailures":0, "hooks":0, "hookFailures":0 }
  ]
}
```

Only the MSDC harness (`msdc-harness`, or qualified identity `msdc-harness@msdc-plugins`) is recognized.
Claude observations come from `SessionStart` hook attachments, one observation per session start
([ADR-0026](adr/0026-count-one-harness-activation-per-session-start-and-only-from-output-with-harness-evidence.md)):
the consecutive `SessionStart` attachment rows of the main transcript (a run ends at any other row, after a
`hook_additional_context` row, or at a `hook_success` row with a different `toolUseID`) are one start. A row counts
only when it carries harness evidence (a contract line for the configured plugin or a plugin path in `stdout`);
a start without any yields no observation, so another plugin's output is never an activation. The observation
takes the earliest timestamp among the rows with evidence. An attachment inside a report turn yields none. The version
is read, in order, from the line `msdc-harness-version: <name>@<semver>` that plugin 0.34.1 and later print
first in the SessionStart context (evidence `contract`), then from a `msdc-harness/<version>/` path in
`stdout` (evidence `hookPath`), over all rows of the start ([ADR-0006](adr/0006-harness-version-line-contract.md),
read per start by ADR-0026). A Claude activation therefore never has evidence `unknown`; `unknown` remains for a
Copilot `invocation` without a valid `pluginVersion`.
The line is read only from a `hook_success` `stdout` and a `hook_additional_context` `content`, anywhere in the
text (stdout is a JSON string, so line breaks are escaped), and the first line whose `<name>` equals the
configured plugin name wins; other names and other `msdc-harness-<key>:` lines are ignored. When both a line and
paths are found and agree the result is `contract`; when they differ, or several path versions are found, it
is `conflicting` (version null). Both plain-text paths and JSON-escaped
path separators inside JSON-valued stdout are supported. No hook stdout or paths are returned or persisted
by this feature. `hookPath` is **indirect evidence**, not a verified plugin activation record. A `conflicting`
Claude activation (null version) resets attribution to unknown; a start without harness evidence yields no
activation and does not reset it. Copilot never resets a window this way: its activations always carry the version
from the line, and an `invocation` observation without a valid `pluginVersion` is `unknown` but starts no window.
Tool executions must start and finish strictly
within a recorded activation window; same-boundary events, untimed events, and subagent activity
are unattributed. An untimed activation makes all health attribution for that session unknown.

Copilot observations come from two sources. A `hook.end` event with `hookType` `sessionStart` whose
`output.additionalContext` carries the version line for the configured plugin yields an `activation`
observation with evidence `contract`, which starts a version window like a Claude activation; one without
the line yields no observation. Tool calls and hooks made by subagents (`parentToolCallId` set) are not
attributed. Populated `pluginName`/`pluginVersion` fields on `skill.invoked` and
`skill.invoked_ref` events outside report turns yield `invocation` observations. They identify individual
invocations only; they never establish a loaded-version window. Tool-telemetry copies are not used as fallback without
a verified correlation contract. Missing versions are not filled from a majority version or the
currently installed plugin.

### GET /api/v1/sessions/{id}/prompts
The timeline per prompt of one session, read from its transcript. `400` when `id` is not a GUID. When the session has a transcript in the session list, the answer is read from it. When it has none, the answer comes from the stored per-prompt records. `404` when there is nothing to serve: the session is unknown or excluded, the prompt-records consent is not given (a pending or declined new text still counts as given), a delete of the records is pending, discovery of the transcripts still finds the transcript, the session folder of that CLI is missing, or reading the session folders or a stored file fails. These checks have two limits. A transcript that discovery refuses because of a link (a linked file or folder that is not allowed, also when checking it fails with a read error) counts as gone, so stored records are served. A session that the list leaves out only because of what its transcript holds, such as a report fork whose id was not recorded, is served from records stored earlier once its transcript is gone. Every response, errors included, carries `Cache-Control: no-store`.
```json
{
  "sessionId": "guid", "source": "copilot|claude", "transcriptPresent": true,
  "prompts": [{ "index":0, "at":"iso|null", "day":"yyyy-mm-dd|null", "contextTokens":0, "replyMs":0, "agentWorkingMs":0,
    "events": [{ "kind":"compaction|interruption|question", "at":"iso" }] }]
}
```
There is one entry per user turn, in `index` order from 0. No prompt or response text and no id of a prompt is returned. `day` is the local day of `at`. `transcriptPresent` is `false` when the answer comes from the stored records. `at` and `replyMs` are then `null`, and prompts can be missing: one without an id or a time, one older than the retention period, one not stored yet, one of a session with an unreadable line, or one in a stored month file that cannot be read or has a newer schema version. A gap in `index` stays; prompts are never renumbered. `contextTokens` and `replyMs` are `null` when they are not available, never `0` for that reason. They are defined under [Context size per prompt](metrics.md#context-size-per-prompt) and [User reply time per prompt](metrics.md#user-reply-time-per-prompt). `replyMs` is worked out at each request and is stored nowhere.

`agentWorkingMs` is [Agent working time per prompt](metrics.md#agent-working-time-per-prompt), and `events` are [Events in the prompt timeline](metrics.md#events-in-the-prompt-timeline). Both come from the transcript only and are stored nowhere. `agentWorkingMs` is `null` when it is not available. `events` is `[]` when nothing happened and `null` when the transcript is gone or the prompt has no time. **These are for one session at a time: never add up, chart or compare them over sessions** (ADR-0029).

### GET /api/v1/sessions/{id}/time
Where the time of one session went. The figures are in milliseconds, worked out when the transcript is parsed, kept in memory with the session list and never written to disk; only `otherActiveSessions` is worked out at each request. `400` when `id` is not a GUID; `404` when the session is unknown or excluded, or its transcript is gone. Every response, errors included, carries `Cache-Control: no-store`.
```json
{
  "sessionId": "guid", "source": "copilot|claude",
  "main": { "workingMs":0, "blockedMs":null, "waitingOnSubagentsMs":0, "userTurnMs":0, "otherMs":0 },
  "subagents": [{ "index":0, "type":"string|null", "workingMs":0, "blockedMs":null, "waitingOnSubagentsMs":0, "otherMs":0 }],
  "otherActiveSessions": 0
}
```
The parts are defined under [Where a session's time went](metrics.md#where-a-sessions-time-went). `blockedMs` is `null` for both CLIs for now, and `workingMs` includes the time at permission prompts. All values of `main` are `null` when the main agent has no human prompt with a time, for example a session of command rows only. All values of a subagent are `null` when none of its rows is counted, for example when all lie in a report turn; a subagent without a row with a time is not listed. **These figures are for one session at a time: never add up, chart or compare them over sessions** (ADR-0029). `otherActiveSessions` is [Parallel tasks](metrics.md#parallel-tasks) (b): it counts only sessions whose transcript is still there, so an older session can show fewer than there were, also 0, and it is `null` when this session has no activity window.

### GET /api/v1/sessions/live
The sessions that are live now, the most recently active first. Every response, errors included, carries `Cache-Control: no-store`. There is no time, duration or count.
```json
{ "sessions": [{ "id":"guid", "source":"copilot|claude", "title":"string", "project":"string|null", "state":"working|waitingOnUser|userTurn" }] }
```
The states are defined under [Where a session's time went](metrics.md#where-a-sessions-time-went). The answer follows the refresh of the session list, so new sessions are missing while a report or analysis runs. Limits: a permission prompt shows as `working` (for Copilot until #560); between two rows of one Claude answer the state can read `userTurn` until the next refresh; and a closed Claude window stays listed for up to an hour.

### GET /api/v1/overview
Returns all-history aggregates from **all listable indexed sessions**, not one list page:
```json
{
  "generatedAt":"iso", "totalSessions":0, "recentlyActiveSessions":0,
  "previousWeekActiveSessions":0,
  "totalTokens":0, "toolCalls":0, "toolFailures":0, "hooks":0, "hookFailures":0,
  "sessionsWithVersionEvidence":0, "attributedHealthEvents":0, "totalHealthEvents":0,
  "recentSessions":["SessionSummary"],
  "harnessVersions":[
    { "source":"claude|copilot", "version":"string", "cliVersion":"string|null",
      "sessions":0, "directInvocations":0, "activations":0,
      "contractActivations":0, "hookPathActivations":0,
      "toolCalls":0, "toolFailures":0, "hooks":0, "hookFailures":0,
      "sessionIds":["string"] }
  ]
}
```
`recentSessions` contains at most three summaries ordered by last activity descending.
`recentlyActiveSessions` counts sessions with last activity in the preceding seven days (UTC).
`previousWeekActiveSessions` counts sessions with last activity from 14 days back up to, but not including, 7 days back (UTC). A
session has one last-activity timestamp, so one that was active in both weeks counts only in `recentlyActiveSessions`; the
figure is a lower bound (see [metrics.md](metrics.md)).
All other totals cover indexed history, not seven-day usage.
Version rows are grouped by provider, harness version, and recorded CLI version. `sessions` can
overlap between version rows when a session spans updates. `sessionIds` links each row to its evidence.
`activations` is the total of the row's activation observations; `contractActivations` counts those with evidence `contract`
(the `msdc-harness-version:` line) and `hookPathActivations` those with evidence `hookPath` (the install path only, indirect
evidence). A `conflicting` activation has no version and is on no row, so the two counts add up to `activations`.
Health metrics are general session tool/hook outcomes, **not plugin-component failures or causal
regression verdicts**. Guard counts are not added to failure totals; existing reader classifications
are preserved, including Claude hook error and cancelled records classified as failed executions. A Claude hook recorded as
blocking an action or stopping the turn (`hook_blocking_error`, `hook_stopped_continuation`) counts in `hooks` and not in
`hookFailures`.
A guard block is not itself evidence of a regression. Lifetime tokens are never distributed between harness versions.

### GET /api/v1/harness/installations
Returns one result per provider:
```json
[
  { "source":"claude|copilot", "status":"installed|notInstalled|renamed|unavailable|error",
    "checkedAt":"iso",
    "installations":[{ "version":"string", "enabled":true, "scope":"user|project|local|managed|null" }],
    "error":"string|null" }
]
```
`enabled` can be `null` when the CLI does not expose it. `renamed` means a plugin from the configured
marketplace is installed under a different name than the configured plugin name (`error` carries the
explanation); it is logged once. The plugin and marketplace names come from the
`SessionInsights:HarnessPluginName` (default `msdc-harness`) and `SessionInsights:HarnessMarketplace`
(default `msdc-plugins`) options and are used for inventory, version evidence and updates. Inventory is read-only and cached for
one minute; each invocation has a 15-second timeout. The only command executed is the resolved
CLI's `plugin list --json`; it never installs, updates, or invokes a model. Lists can be a JSON
array or an object with a `plugins` array. Unknown output structures, unsupported versions,
timeouts and failed commands have explicit error status, never a successful empty inventory.
Raw CLI stdout/stderr and installation paths are not returned or logged.

Inventory runs in the application directory, not every session project, and describes only that
CLI/account/scope. It does not backfill session history or prove what an open session loaded.
Configured `ClaudeConfigDir`/`CopilotHome` are passed to their CLIs; otherwise inherited
`CLAUDE_CONFIG_DIR`/`COPILOT_HOME` apply. Session discovery respects those same homes unless
`ClaudeRoot`/`CopilotRoot` explicitly overrides the transcript directory.

#### The four folder options are limited to the user's own folders
Session Insights is built to read only the sessions of the user who runs it ([ADR-0017](adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md)).
A configured `ClaudeRoot`, `CopilotRoot`, `ClaudeConfigDir` or `CopilotHome` is therefore used only when it is a
fully qualified path of a local fixed drive (no network path, device path or alternate data stream) that lies inside
the running user's profile (the profile of the Windows token, not the `USERPROFILE` variable) and is owned by that user, or by the
Administrators group while the user's token holds that group (enabled or deny-only). Links are followed, and the
folder they lead to is checked. A folder that does not exist yet is accepted when the nearest existing parent passes and
is not itself a link. When that parent is the user's profile folder itself, it passes whichever account owns it, as long as
it is on a local fixed drive and its owner can be read. A folder that cannot be opened, or whose owner cannot be read, is refused.

This is checked once, at start. When a configured value or an inherited `CLAUDE_CONFIG_DIR` or `COPILOT_HOME` fails, the server does not start the dashboard: it starts only a small
error host that answers `/health`, `/startup` (described above) and the static frontend, so the start-up screen names the option or the environment variable and
what to change. The uninstaller's `--remove-claude-protection` mode is refused only when the Claude Code config folder it would write to is refused (`ClaudeConfigDir`, or `CLAUDE_CONFIG_DIR` when that option is not set). It then prints one fixed sentence, changes nothing and exits with 1. A refused `ClaudeRoot`, `CopilotRoot`, `CopilotHome` or `COPILOT_HOME` does not stop it, because the removal reads and writes only that folder's `settings.json`.
An inherited `CLAUDE_CONFIG_DIR` or `COPILOT_HOME` is checked at start too when its option (`ClaudeConfigDir`, `CopilotHome`) is not set; an option of only white space counts as not set. It is refused when the folder belongs to another account or group (also Administrators, outside the profile), when its owner cannot be read, when it is not on a local fixed drive or cannot be resolved, or when it is not a full path. An own folder outside the profile on a local fixed drive is accepted. The CLIs that the app starts inherit the checked value. The defaults are not refused; a default folder that is not own raises the folder flag.

A link below the two session folders is not read when its target is on a network or is a device name, or raises the folder flag (#659); only a count is logged, and no flag is raised for it.

#### The own-sessions confirmation of a usage-history give (server side, issue #657)
When the resolved source folders are not all known to be the user's own, a source folder flag is raised. The consent layer then
asks for a confirmation on every `usage-history` give, and pauses the storing of usage history when the confirmation no longer covers the folders. The 409 responses are
those of [the consent PUT](#put-apiv1usage-historyconsent); the prompt and its wording belong to the consent screens. This is the server side behind them.
- **Input.** `ConsentShown.Confirmation` carries the kinds the user confirmed per source (`claude`, `copilot`). The kinds are the results
  that raise the flag: `other-owner`, `owner-unknown`, `not-local`, `not-fully-qualified`. It is sent on every `usage-history` give while a
  flag is raised, a re-confirmation included (a re-confirmation is a new give; there is no separate action). It is ignored when no flag is
  raised, and by decline, withdraw and `agent-names`.
- **Refusals, before the lock and before anything is written** (a refused give leaves no file, no lock and no data root).
  `FolderNotConfirmable` when a raised folder has no final path (a network location, a folder that cannot be opened, a missing folder
  below a folder owned by someone else other than the user's profile folder itself, an unresolved user profile, or a reading that failed): no box can be shown. A change of the
  folder setting can resolve a network location, an entry that cannot be opened by that setting and a folder below another owner's folder; it cannot resolve an unresolved user profile, and a failed reading may resolve on a later reading. `FolderConfirmationRequired` when the confirmation does not name every raised kind per source. `FolderNotConfirmable` wins.
- **Record.** The answer gets an optional field `folderConfirmation`: `{"folders":[{"source":"claude","kind":"other-owner","hash":"<64 hex>"}]}`.
  The hash is an HMAC-SHA256 of the folder's final path (as the system resolves it, never the configured text), made with a key kept in
  `folder-confirmation.key` in the data root (user-only access). The key is created before the grant salt and is kept by a Clear and by a
  withdrawal of `agent-names`. A withdrawal of `usage-history` empties the `folders` list of every confirmation in the same write that records the
  withdrawal (the answer and its time stay) and deletes the key after the history; uninstall removes it too. It is never exported. The field is
  additive and optional, `schemaVersion` stays 1, and an answer without it reads as before.
  A value of the wrong type, or a folder without `source`, `kind` or `hash`, makes the record unreadable like any other malformed answer.
- **Pause.** While the state is `given`, a flag is raised and the latest give does not cover every raised folder (same source, same kind, same hash
  of the current final path, under the current key), the `usage-history` gate answers false: the writer, recovery at start, the removal of excluded
  sessions and "start a new project key" refuse and delete nothing. `agent-names` follows the consent state only. Clear and withdraw stay available.
  The pause ends at the next gate call after a give that carries a covering confirmation, or when the flag is no longer raised. The sessions of the pause are then back-filled.
- **Status.** `IOwnSessionsStatus.Read()` returns `FlagRaised`, `Confirmable`, `CoveredByLatestGive` (true only when a flag is raised and covered) and
  `RaisedKinds`, with no path or hash, and creates no file. A paused store is `given && FlagRaised && !CoveredByLatestGive`.

### Harness updates
- `GET /api/v1/harness/updates` returns one maintenance state per provider.
- `POST /api/v1/harness/updates/check` queues a marketplace check.
- `POST /api/v1/harness/updates/{source}` queues an available update and returns its state.

Each state includes `source`, `status`, `latestVersion`, `available`, `checkedAt`, `error`,
`completedAt`, `completionStatus` (`succeeded|error|null`), and `completionError` (`string|null`).
`status` and `error` describe current maintenance progress. The three completion fields describe
the last finished installation and remain unchanged during subsequent checks or while another
installation is queued/running. They are null until an installation finishes and are kept in
memory until application restart. Clients use `completedAt` to deduplicate completion notifications
and refresh inventory, and `completionStatus`/`completionError` for the outcome, not the current
maintenance status/error.

If Copilot's marketplace browse output omits the plugin version, the check reads the refreshed
registered catalog from a temporary CLI cache (or the registered local directory). It uses the
harness entry's version, falling back to the plugin manifest for a plugin bundled with the
marketplace. Checking does not install or update the plugin.

### Application update ([ADR-0024](adr/0024-check-for-updates-in-the-server-and-start-them-from-the-dashboard-or-the-tray.md))
- `GET /api/v1/app/update` returns the server's last result: `currentVersion`, `latestVersion`, `latestTag`,
  `available`, `error`, `checkedAt` and `canUpdate`. `Cache-Control: no-store`. It makes no GitHub call.
- `POST /api/v1/app/update/check` runs a live check and returns the same fields plus `fresh`. The server is the only
  component that asks GitHub: at startup, every four hours and on this request. No GitHub call happens within 15
  minutes of the last completed attempt, whoever asks; then `fresh` is `false` and the existing result comes back.
  Callers that arrive while a check runs share it.
- `POST /api/v1/app/update` with `{ "tag": "vX.Y.Z" }` starts the verified update and returns 202. The tag is the only
  input and must be the available tag; the install path and the port come from the server. The server first runs the
  same live check as `POST /api/v1/app/update/check`, with the same 15-minute minimum, so a newer release it finds makes
  the tag no longer the available one and the start is refused. A check that fails does not block the start: the updater
  asks GitHub itself and decides. 400 when the tag is not a
  stable release tag. 409, each with a fixed `detail`: a source install ("This installation cannot update itself.
  Install a release build first."), nothing available or another tag ("The available update changed. Check again."),
  a start already running ("An update is already starting."), or an active report or Evolve run ("A report or Evolve
  run is still running. Update when it has finished."). 422 when the task did not start ("Could not start the update
  (Task Scheduler refused it). Nothing was changed."); nothing was changed then. After a 202, new report and Evolve
  runs get 409 with `"code": "update_starting"` until the server stops, the start fails, or 10 minutes pass.

`latestVersion`, `latestTag` and `available` are those of the last good check. `error` is the outcome of the last
attempt, a fixed code without a path or response body: `none`, `not-checked`, `rate-limited`, `not-ready`,
`unreachable`, `invalid-release` or `source-install`. `canUpdate` is `false` on a source install, which makes no
GitHub request at all.

### Reports
ReportRun:
```json
{ "id":"string","sessionId":"string","version":1,
  "status":"queued|running|succeeded|failed|cancelled",
  "cli":"copilot|claude","forked":false,"forkedSessionId":"string|null",
  "startedAt":"iso","finishedAt":"iso|null","durationMs":0,"exitCode":0,"error":"string|null",
  "savedCopy":"notStarted|deleted|notConfirmed|null" }
```
`savedCopy` is what is known about the copy that Copilot CLI saves of a run: `notStarted` (no CLI was started, for either CLI), `deleted` (deleted, or the run was stopped before there was one) or `notConfirmed` (it can still be there). It is `null` while the run is active, for a Claude run that started, and for a run from before this field.
- `POST /api/v1/sessions/{id}/reports` → `202` ReportRun (new version). `409` with ProblemDetails `"code": "report_running"` if a run for that session is already queued/running, and `409` with `"code": "update_starting"` ("An update is starting. Try again in a few minutes.") while an update is starting; evolve analysis answers the same `update_starting` 409. Prompt is fixed server-side: `Give me a session report in markdown format`.
- `GET /api/v1/sessions/{id}/reports` → `200 [ReportRun]`, newest first.
- `GET /api/v1/sessions/{id}/reports/{runId}` → `200 ReportRun`.
- `GET /api/v1/sessions/{id}/reports/{runId}/content` → `200 text/markdown` (404 until succeeded).
- `GET /api/v1/sessions/{id}/reports/{runId}/download` → same, `Content-Disposition: attachment; filename="session-<id>-v<version>.md"`.
- `POST /api/v1/sessions/{id}/reports/{runId}/cancel` → `202 ReportRun` (409 if not running).

Storage: `%LOCALAPPDATA%\SessionInsights\reports\<sessionId>\v<version>.md` and `v<version>.json` (the ReportRun).

### Continue in CLI
- `SessionDetail.canContinue` (bool): the session's working folder still exists.
- `POST /api/v1/sessions/{id}/continue` body `{ "force": false }` → `204`. Opens a terminal in the session's folder and runs `copilot --resume=<id>` or `claude --resume <id>`. The folder and CLI come from the server, never the client.
  - `404` unknown session; `400` id is not a GUID.
  - `409` a report run is active for the session (never forceable).
  - `409` with ProblemDetails extension `"code": "session_active"` when the session had activity in the last 5 minutes; resend with `force: true` to proceed.
  - `422` the working folder no longer exists, or the terminal cannot be started.
- `POST /api/v1/sessions/{id}/open-in-desktop` body `{ "force": false }` → `204`. Runs `claude --desktop --resume <id>` in the session's folder without a window, and answers when the command has finished (ADR-0030).
  - `404`, `400` and both `409` answers as for `continue`.
  - `422` a Copilot session, a working folder that no longer exists, or Claude Code did not open the session (too old, not found, no answer in time, or any other refusal).
- `GET /api/v1/settings` → `200 { "terminal": "wt-pwsh", "terminals": [{ "id":"", "label":"", "available":true }] }`.
- `PUT /api/v1/settings` body `{ "terminal": "<id>" }` → `200` same shape. `400` for an id outside the fixed set: `wt-pwsh`, `wt-powershell`, `wt-cmd`, `pwsh`, `powershell`, `cmd`. Stored in `%LOCALAPPDATA%\SessionInsights\settings.json`. A stored choice that is unavailable falls back to `wt-pwsh` at launch time.

### Application log
- `GET /api/v1/logs` → `200 { "fileName": "session-insights-20261112.log", "content": "...", "truncated": false }`.
- Returns UTF-8 text from the latest backend log file under the configured data root, oldest-to-newest within that file, capped at its last 256 KiB. When truncated, the partial first line is omitted. No client-supplied paths are accepted.
- No log file returns `{ "fileName": null, "content": "", "truncated": false }`. Read failures return ProblemDetails, not an empty log. Responses are marked `Cache-Control: no-store` and require the same API token as all other API endpoints.
- Diagnostic text can contain local paths, session identifiers and exception details, but no raw CLI output is added for report runs. The UI links to this page only from **Options → Application Log**.

### GET /api/v1/trends

The weekly figures of the stored usage history ([ADR-0008](adr/0008-usage-snapshot-store.md)). Read-only. Every response, errors included, carries `Cache-Control: no-store`.

Query, all optional: `from` and `to` (local dates `yyyy-MM-dd`, inclusive), `source` (`claude` or `copilot`), `project` (the 64 hexadecimal characters of a `projects[].id`). `400` ProblemDetails for an invalid date, `from` after `to`, a `from` that is not a Monday, a `to` that is not a Sunday, an unknown source or a malformed project. When both dates are sent, the range is therefore whole weeks. Each date is checked when it is sent, and leaving one or both out stays valid. An unknown project is `200` without sources. There is no other grouping than by ISO week.

```json
{
  "usageHistory": "given",
  "clearPending": false,
  "storeUnreadable": false,
  "heldSessions": 0,
  "projects": [{ "id": "<hash>", "name": "checkout-service", "from": "2026-11-24",
                 "sessions": [{ "source": "claude", "sessions": 12 }, { "source": "copilot", "sessions": 3 }] }],
  "sessionsWithoutProjectName": [{ "source": "claude", "sessions": 4 }],
  "sources": [{
    "source": "claude",
    "historyFrom": "2026-11-24",
    "otherProjectKeys": [{ "from": "2026-11-24", "to": "2026-12-03" }],
    "weeks": [{
      "week": "2026-W50", "complete": true, "sessions": 14,
      "inputTokens": 0, "outputTokens": 0, "cacheReadTokens": 0, "cacheWriteTokens": 0, "reasoningTokens": null,
      "models": [{ "model": "example-model", "tokens": 0, "sessions": 9 }],
      "toolCalls": 0, "toolFailures": 0,
      "hooks": 0, "hookFailures": 0,
      "skillInvocations": 0, "sessionsWithSkills": 0,
      "subagentInvocations": 0, "sessionsWithSubagents": 0,
      "harnessSessions": 11
    }]
  }]
}
```

The consent states:

| `usageHistory` | Figures |
|---|---|
| `given`, `new-text-pending`, `new-text-declined` | the stored history |
| `not-asked`, `declined`, `withdrawn`, `record-missing`, `record-unreadable` | none: `projects`, `sessionsWithoutProjectName` and `sources` are empty. The stored rows are not read, so `storeUnreadable` is `false` whatever the state of the files |

- There are also no figures while `storeUnreadable` (the store's index or journal cannot be read) or `clearPending` (a Clear is not finished) is true. While `clearPending` is true the rows are not read and `storeUnreadable` is false. In the three states with history, a stored file that cannot be read for another reason, without a pending Clear, gives `500` ProblemDetails without a path.
- `stopped` is sent, as `true`, only while a withdrawal of `usage-history` is not saved and the state is not `withdrawn`; `projects`, `sessionsWithoutProjectName` and `sources` are then empty.
- `heldSessions` is the writer's count of held sessions. It is left out until the first pass that wrote, and in every state but `given`.
- Claude and Copilot are separate entries in `sources` and are never added up. Sums use each stored slice once; session totals count towards `sessions` only, and so does a row without any figure (see "What the store keeps" in [metrics.md](metrics.md#what-the-store-keeps)).
- Weeks are ISO 8601 weeks of the local day, from the later of `from` and `historyFrom` (the first stored day of the source) to the earlier of `to` and today. `complete` is true when all seven days are inside `from`..`to` and the Sunday is before today.
- `null` means not known or not available, never 0. A week without stored rows for the filters is listed with every figure null, `sessions` included, and `models: []`.
- `hooks` is the number of recorded hook runs and `hookFailures` the number of those stored as failed. 0 means that none was recorded, which is also the case when no hooks are set up; it does not prove that no hook ran. `null` means not known or not available, never 0. There is no separate figure for blocks by a hook.
- `models[].tokens` is input, output, cache read and cache write tokens of the slices; reasoning is part of output. `models[].sessions` of a named model counts the sessions with any stored row for it, a per-model session total included, so a model can have sessions and `tokens: null`. Tokens stored without a model name are one entry with `model: null`, only when there are any.
- `harnessSessions` counts the sessions with a stored row that says the harness was in use (seen as an activation or an invocation; the row holds yes or no). No harness version is stored or returned.
- `projects` follows the `source` filter only, not the dates or the project. It holds the stored projects that a session still on disk can name (the last part of its working folder, not stored); `from` is the first stored day. Sessions of projects without a name are counted in `sessionsWithoutProjectName`. Both session counts are lists per source (`source`, `sessions`), with only the sources that have one; there is no count over both.
- With `project`, `otherProjectKeys` lists per source the day ranges stored under another project key, where the app cannot tell whether rows belong to this project. Without `project` it is empty.
- No agent, skill, subagent or plugin name, session id, cost or version is returned. Names have their own endpoint.

### GET /api/v1/trends/names

Usage by name of skills, subagents and plugins over the selected range, from the stored usage history ([ADR-0008](adr/0008-usage-snapshot-store.md)); the definitions are under "Usage by name" in [metrics.md](metrics.md#usage-by-name). Read-only. Every response, errors included, carries `Cache-Control: no-store`.

The query and its `400` rules are those of `GET /api/v1/trends`. The range is one total per name, not a series: the days from `from` (or the first stored day) to the earlier of `to` and today, both inclusive. A `from` that is sent is a Monday, so these are the rows of the weeks of `/api/v1/trends`.

```json
{
  "usageHistory": "given",
  "agentNames": "given",
  "clearPending": false,
  "storeUnreadable": false,
  "sources": [{
    "source": "claude",
    "sessions": 41,
    "kinds": [
      { "kind": "skill", "invocations": 37, "names": [{ "name": "release-notes", "invocations": 12, "sessions": 6 }] },
      { "kind": "subagent", "invocations": null, "names": [] },
      { "kind": "plugin", "invocations": null, "names": null }
    ]
  }]
}
```

- Names are returned only when both `usageHistory` and `agentNames` (the consent state of `agent-names`, with the same values) are `given`, `new-text-pending` or `new-text-declined`, the store is readable and no Clear is unfinished. Otherwise `sources` is empty.
- In any other pair of states, and while `clearPending` is true, the rows are not read, so `storeUnreadable` is `false`. When they are read, a stored file that cannot be read for another reason gives `500` ProblemDetails without a path.
- `stopped` is sent, as `true`, only while storing names is stopped because a withdrawal is not saved and the names are not `withdrawn`; `sources` is then empty.
- Claude and Copilot are separate entries in `sources` and are never added up; only sources with a stored row in the range are listed. `sessions` counts the sessions of that source with any stored row in the range.
- Every source has the kinds `skill`, `subagent` and `plugin`, and the kinds are never added up: a plugin's invocations are skill invocations too.
- `names: []` means the source records the kind and the range holds no name. `names: null` means the source does not record the kind, so it is "not available" and not "none used": this is `plugin` for Claude.
- `invocations` of a kind is the stored counter over the rows in range, so the names can add up to less (names were not kept for part of the history). It is `null` for plugins, which have no counter, and when no row holds a value.
- A name's `invocations` is the sum of its name rows whose contribution row is in the range, and its `sessions` counts the distinct sessions of those rows. `name: null` stands for invocations the CLI recorded no name for.
- Names are listed most used first, then A to Z.

### The stored usage history: GET, GET and PUT consent, DELETE, GET export and POST project-key on /api/v1/usage-history

What is stored, what the user can do with it, and what is left unfinished ([ADR-0008](adr/0008-usage-snapshot-store.md), [ADR-0017](adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md)). No route here takes a parameter, only the consent PUT takes a body, and none imports anything: the confirmation before a Clear is the screen's, and the list of routes under this path is closed. Every response, errors included (401, 403, 409, 500), carries `Cache-Control: no-store`. A `409` has a fixed kebab-case `code` and a `detail` of developer text; no answer carries a path other than `dataFolder` below, and none names a file other than the leaf names in `asideConsentFiles` (the export also lists the leaf names of the store files it holds, see its section).

Where a code is said to mean the request "conflicts with the current state of a local file", it can succeed later. A failure that is not an `IOException` or `UnauthorizedAccessException` is a generic `500` that names no file.

#### GET /api/v1/usage-history

```json
{
  "usageHistory": "given",
  "agentNames": "not-asked",
  "usageHistoryText": { "current": 1, "given": 1 },
  "agentNamesText": { "current": 1, "given": null },
  "clearPending": false,
  "storeUnreadable": false,
  "excludedSessionsUnreadable": false,
  "heldSessions": 0,
  "projectKey": "present",
  "summary": { "months": 3, "earliestDay": "2026-10-05", "rows": 1200, "bytes": 345678, "namesHeld": true, "nameRows": 40 },
  "asideConsentFiles": [ { "name": "consents.unreadable-20261220T101500Z.json", "bytes": 812 } ],
  "dataFolder": "the effective data folder",
  "folderFlags": {
    "dataRootConfigured": false,
    "dataRootSynchronised": false,
    "dataRootNetwork": false,
    "sourceOrConfigFolderConfigured": false,
    "processUserDiffersFromSourceOwner": false,
    "needsOwnSessionsConfirmation": false
  },
  "actions": {
    "clear": { "available": true, "reason": null },
    "newProjectKey": { "available": false, "reason": "project-key-present" }
  }
}
```

- `usageHistory` and `agentNames` are the consent states, with the values of [`GET /api/v1/trends`](#get-apiv1trends) (`given`, `new-text-pending`, `new-text-declined`, `not-asked`, `declined`, `withdrawn`, `record-missing`, `record-unreadable`). `usageHistoryText` and `agentNamesText` give the current text version and the version of the latest `give` (`null` when there is none). For `agent-names`, only answers after the latest withdrawal of the usage history count.
- `excludedSessionsUnreadable` says that the list of the app's own sessions, `excluded-sessions.json`, cannot be read, so usage history waits and nothing is deleted (#743). It is `true` only while `usageHistory` is `given`, `new-text-pending` or `new-text-declined`, and `false` while `clearPending` is true. It is not part of `storeUnreadable`.
- `heldSessions` is the writer's count of held sessions, left out until the first pass and while `clearPending` is true. `0` is a value.
- `projectKey` is `present`, `missing` (no key file) or `unreadable` (the file exists and cannot be used; whether it exists goes by file name only, so a `salt.json` of somebody else's is also reported so).
- `summary` describes the stored history: `months` (distinct months of the stored days), `earliestDay` (`null` without rows), `rows`, `nameRows`, `bytes` (the files in the history folder that have one of the app's own file names, the key file and the Clear time included; other files do not count, and no file is opened, so a file of somebody else's under one of those names still counts) and `namesHeld`. The four figures `months`, `earliestDay`, `rows` and `nameRows` are `null` ("not known", never `0`) only when reading the stored rows threw (for example a month file that another program holds); `storeUnreadable` is then `false`, and `bytes` and `namesHeld` are still given. When the index or the journal cannot be read (`storeUnreadable` is `true`) the summary is filled with what could be read, and the Clear, the export and the aside list stay available.
- `asideConsentFiles` lists the leaf names and sizes of the copies of an unreadable consent record that were set aside, in ordinal order of the name.
- `dataFolder` is the effective data folder, a local path the user can open. It is the only path in any answer of this resource.
- `folderFlags` holds the six flags of the setup. `needsOwnSessionsConfirmation` says that a source folder flag is raised; it does not say that writing is paused (a give that covers the folders keeps writing going). The pause shows as `usageHistory: "given"` with `actions.newProjectKey.reason` `history-not-recording`.

**While a Clear is not finished** (`clearPending` is `true`) the same object is returned with `"storeUnreadable": false`, `"summary": null`, `"asideConsentFiles": null` and no `heldSessions`: no figure and no name is read or returned, also when the unfinished Clear was found only by the second read of this request. The states, text versions, `projectKey`, `dataFolder`, `folderFlags` and `actions` are still given. `actions.clear` is `{ "available": true, "reason": null }` (trying the Clear again) and `actions.newProjectKey` is `{ "available": false, "reason": "clear-not-finished" }` (`history-not-recording` instead when the usage history is not being recorded, which is checked first).

**`actions`.** One entry per action, `{ "available": bool, "reason": string | null }`, with `reason` `null` when `available` is `true`. A client shows the two actions differently, and the contract says so on purpose: the **Clear button is always shown and is disabled, with its reason, when `actions.clear.available` is `false`**, and the **"start a new project key" button is replaced by its refusal text when `actions.newProjectKey.available` is `false`**. Export is always available, so it has no entry.
- `clear`: `available: false` means a Clear now would delete nothing and record nothing; the only reason is `nothing-to-clear`. The DELETE is still accepted then and answers `200` `nothing-to-clear`. The rule follows the Clear itself (below, "no history folder" also means a folder that holds only files the app did not write; this check goes by file name only): (1) an unfinished Clear is available (trying again); (2) when the latest non-decline `usage-history` answer is a `withdraw`, `nothing-to-clear` only when there is no history folder, no unfinished Clear, no set-aside consent file and no key for confirmed folders, and the files can be listed, else available (the DELETE then finishes the withdrawal); (3) otherwise `nothing-to-clear` when there is no history folder and the latest non-decline answer is not a `give`; (4) else available. **The Clear rule turns on the latest non-decline `usage-history` answer being `give`, not on a state:** while it is a `give`, Clear is enabled, also with no stored rows and also when that give has an outdated text version, because a Clear then still records its time in `consents.json`, and in the Clear time file of the history folder when that folder exists. That recorded time stops a later back-fill from bringing earlier transcripts back.
- `newProjectKey`: `available: false` means starting a new project key would be refused now, with `reason` one of the codes of that refusal, in this order: `history-not-recording` (the usage history is not being recorded: no `give`, or writing is paused), `clear-not-finished`, `project-key-present`, `project-key-unreadable` (also given for a `salt.json` of somebody else's, although the route treats that file as missing), `clear-time-unreadable` (the time of the last Clear cannot be read; a read that throws is "not known" and gives no refusal). `available: true` is no promise: the write can still be refused (`folder-not-restricted`, `project-key-failed`), or the state can have changed. The route of that action is [`POST /api/v1/usage-history/project-key`](#post-apiv1usage-historyproject-key).

#### GET /api/v1/usage-history/consent

The consent questions, the texts to show and what the own sessions need ([ADR-0021](adr/0021-store-developer-insights-in-sqlite-next-to-the-metric-jsonl-files.md#amendment-2026-12-19-consent-is-the-lawful-basis-of-the-usage-history-metrics-543)). It takes no parameter and writes nothing. Nulls are written as `null`.

```json
{
  "usageHistory": {
    "state": "not-asked",
    "asks": true,
    "version": 1,
    "revision": 1,
    "variant": "default-folder",
    "form": "normal",
    "text": {
      "title": "...",
      "versionLabel": "Version 1",
      "parts": [ { "label": null, "text": "...", "strong": true }, { "label": "What it covers", "text": "...", "strong": false } ],
      "moreInformation": [ { "heading": "...", "text": "..." } ]
    }
  },
  "agentNames": { "state": "not-asked", "asks": false, "version": 1, "revision": 1, "variant": "default-folder", "form": "normal", "text": { "...": "..." } },
  "ownSessions": {
    "flagRaised": false,
    "confirmable": true,
    "paused": false,
    "raised": [],
    "block": null,
    "banner": null,
    "notices": []
  }
}
```

- `usageHistory` and `agentNames` hold one consent kind each. `state` has the values of the consent states above. `version`, `revision`, `variant` and `form` name the text in `text`: the current version and revision, the location variant (`default-folder`, `configured-folder`, `synchronised-folder`, `synchronised-default-folder`, `network-folder`, `network-default-folder`) and the form (`normal`, or `stored-data` while rows of that kind are stored, in every state).
- `text`: the first layer is `title`, `versionLabel` and `parts`, the second layer ("More information") is `moreInformation`. A screen shows every part, with `label` in front when it is not `null`, and a part with `strong` `true` in bold as a whole.
- `asks` says whether the consent prompt opens for this kind. It is `false` for both kinds while a source folder is raised that cannot be confirmed. For `agentNames` it is `true` only while the usage history is `given` or itself asks. It decides opening only, not whether an open question stays.
- `ownSessions.flagRaised` and `confirmable` say whether a `give` of the usage history needs a confirmation of the session folders, and whether one can be made. `raised` holds one entry per source (`claude`, `copilot`) and kind (`other-owner`, `owner-unknown`, `not-local`, `not-fully-qualified`), with the `reason` as the screen says it; it is empty when the folders could not be read at all.
- `block` (`heading`, `warning`, `confirmation`, `consequence`, `record`) is the text of the confirmation, given only while the flag is raised and confirmable.
- `paused` is `true` while the usage history is `given`, a folder is raised and the latest confirmation does not cover it: nothing new is stored. `banner` (`title`, `context`) is given only then.
- `notices` is a list of `{ "id", "text" }` in the order to show them: `cannot-switch-on`, `cannot-check`, `paused`, `resume`, `not-while-paused` (shown in the place of the new project key action, only while the key is missing), `stored-without-record` (usage history is stored and no `give` is on record; shown muted beside the delete actions, not as an alert), `record-lost` (usage history is stored and no `give` or unfinished withdrawal of it is on record), `names-record-lost` (names are stored, no `give` or `withdraw` of `agent-names` is on record, no withdrawal of `usage-history` is unfinished and `record-lost` is not sent), `history-earlier-permission` (`usage-history` is `new-text-pending` or `new-text-declined`: the earlier permission still applies) and `names-earlier-permission` (the same for `agent-names`). The last two are shown in the row of their kind on the usage history card and in a question that returns because of a new text. While `record-lost` or `names-record-lost` is sent, the screens show a notice with the choices, the consent question does not open by itself and `record-lost` replaces the muted line. Further ids (#924): `record-cannot-open` and `record-newer` (sent whenever `consents.json` cannot be opened or is from a newer version; `stored-without-record`, `record-lost` and `names-record-lost` are then not sent), `withdrawal-not-saved` and `names-withdrawal-not-saved` (storing is stopped and the record does not say withdrawn; the text depends on why the record cannot be used), `restart-needed` (`usage-history` is given and the start-up work is not done), `deletion-unfinished` and `deletion-unknown` (`usage-history` is withdrawn and something is still held, or the files cannot be listed).

The form is read under the store lock. When the lock cannot be taken (after about 10 seconds), or a file cannot be read, the whole request is a generic `500` that names no file: no form is ever guessed. One exception: after a recorded withdrawal of `usage-history`, stored data that cannot be listed counts as held (`stored-data` form, no question), so that the view loads and its notices say what is known (#924).

#### PUT /api/v1/usage-history/consent

The answer to one consent question. It is the only route of this resource with a body.

```json
{
  "kind": "usage-history",
  "action": "give",
  "textVersion": 1,
  "textRevision": 1,
  "textVariant": "default-folder",
  "textForm": "normal",
  "surface": "prompt",
  "ownSessions": [ { "source": "claude", "kind": "other-owner" } ]
}
```

- `kind` is `usage-history` or `agent-names`, `action` is `give`, `decline` or `withdraw`, `surface` is `prompt` or `settings`.
- `textVersion`, `textRevision`, `textVariant` and `textForm` name the text the screen showed: send back `version`, `revision`, `variant` and `form` of that kind from [the consent view](#get-apiv1usage-historyconsent). A `withdraw` needs `kind`, `action` and `surface` only; the other fields are not read.
- `ownSessions` holds the raised folder kinds the user confirmed, one entry per `source` and `kind` as `ownSessions.raised` of the view gives them. It is used by a `give` of `usage-history` while a source folder is raised.

The answer is `200`. A `give` and a `decline` delete nothing and answer `{ "deleted": null }`. A `withdraw` is accepted in every state and answers with what it deleted:

```json
{ "deleted": { "months": 3, "rows": 1200, "bytes": 345678, "nameRows": 40 } }
```

The counts are read just before the withdrawal. A count that cannot be known (an unfinished Clear, an unreadable store) is `null`, never `0`. A withdrawal of `agent-names` deletes name rows only: `months` and `rows` are `0` and `bytes` is `null`.

`400` (ProblemDetails, nothing written): an unknown `kind`, `action` or `surface`; for a `give` or `decline` a missing version, a revision that does not exist, or an unknown variant or form; in `ownSessions` an unknown source, or a kind that is unknown or raises no flag. A body that cannot be read (none, `null`, broken JSON, a value of the wrong type) is also `400`, as the validation problem of the framework: an `errors` object, no `code`, and `Content-Type: application/json`. A body that is not sent as JSON is `415`.

A `409` writes nothing, except the two "not finished" codes:

| `code` | When |
|---|---|
| `text-outdated` | A `give` or `decline` of a version that is not the current one, or a `give` whose variant is not the variant of the folder today. Read the view again and ask again. A changed `form` is accepted: the record names the form that was shown. |
| `already-given` | A `decline` while the state is `given` (another tab answered first). Switching off is a `withdraw`. |
| `consent-required` | A `give` of `agent-names` while `usage-history` is not `given`. |
| `folder-confirmation-required` | A `give` of `usage-history` while a source folder is raised and `ownSessions` does not name every raised kind per source. |
| `folder-not-confirmable` | A `give` of `usage-history` while a raised source folder cannot be checked. |
| `folder-not-restricted` | The history folder could not be limited to the user's account. |
| `answer-not-saved` | The answer could not be written. |
| `withdrawal-not-finished` | The withdrawal of `usage-history` is recorded and its deletes did not finish. The state is `withdrawn`; a Clear or the next start finishes it. |
| `withdrawal-not-saved`, `names-withdrawal-not-saved` | The withdrawal of that kind is not saved, because a file could not be read or written. Storing of the kind is stopped until the app restarts (a history stop covers the names). |
| `withdrawal-not-saved-record-cannot-open`, `names-withdrawal-not-saved-record-cannot-open` | The same, while `consents.json` cannot be opened. |
| `withdrawal-not-saved-record-newer`, `names-withdrawal-not-saved-record-newer` | The same, while `consents.json` is from a newer version. |
| `record-cannot-open`, `record-newer` | A give or a decline is not saved, because `consents.json` cannot be opened or is from a newer version. Nothing is renamed or written. |
| `names-withdrawal-not-finished` | The withdrawal of `agent-names` is recorded and not every name is deleted. Withdraw again to finish deleting them. The app also tries again at its next start. |

A failure that is not a file failure is a generic `500` that names no file.

#### DELETE /api/v1/usage-history

The Clear. No body, no confirmation token. It deletes the stored history (rows, names, index) and, unless stated below, keeps the key file, the Clear time file and the set-aside consent copies, and records the time of the Clear.

It deletes only files the app wrote in the history folder. A file counts as the app's own when it has one of the app's file names, unless its content shows that it is somebody else's; a damaged or empty file with such a name is deleted. Every other file and folder stays, and a folder goes only when nothing is left in it. A file of somebody else's under a name that a write needs, for example `cleared.json`, is renamed in the same folder, not replaced.

| Answer | `code` | When |
|---|---|---|
| `200` `{ "result": "done" }` | | The Clear finished. |
| `200` `{ "result": "done-without-access-rule" }` | | The Clear finished; the folder access rule could not be set. A client may show the normal success text. |
| `200` `{ "result": "nothing-to-clear" }` | | There was nothing to delete and nothing to record. |
| `409` | `withdrawal-not-finished` | The latest non-decline `usage-history` answer is a `withdraw` and the deletes of that withdrawal did not finish. Detail: "Your permission is withdrawn, but not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start." |
| `409` | `clear-not-finished` | A Clear failed and left its marker (or the marker cannot be read). Detail: "The Clear is not finished." |
| `409` | `clear-failed` | A Clear failed before it changed anything: "Nothing was cleared. A file could not be changed." |

- **The recorded withdrawal wins over the marker.** The Clear takes its withdrawal branch whenever the latest non-decline answer is a `withdraw`, whether or not an unfinished-Clear marker exists, so a failed DELETE in that case is always `withdrawal-not-finished`. In every other case the marker decides: marker missing is `clear-failed`; marker present, unreadable or not readable at all is `clear-not-finished`.
- **The withdrawal branch deletes more.** When the Clear finishes a recorded withdrawal it deletes every file the app wrote in the history folder, the key file and the Clear time file included, and the set-aside consent copies; the history folder itself goes when nothing is left in it. In every other Clear the key file, the Clear time file and the set-aside consent copies are kept.
- **Pick the text from the 409 code, not from `clearPending`.** `withdrawal-not-finished` usually comes with `clearPending` `false` (the next GET shows `usageHistory: "withdrawn"`, usually with `summary.bytes` above `0`), and with `clearPending` `true` when a marker was left by an earlier failed Clear. `clear-not-finished` comes with `clearPending` `true` on the next GET. The hand steps of an unfinished Clear keep the key file and the Clear time file; they are wrong for a withdrawal, which is why the two have their own codes. After a reload, `usageHistory` is `declined` instead of `withdrawn` when a decline followed the withdrawal.
- A decline after a withdrawal does not make the withdrawal "not recorded": the rule reads the answer list, not the state.
- Known limits, both in the safe direction (the user is told data remains when it may not): a start-up that finishes a marker that is already durable reports a failure with no marker when another program holds the marker's temporary file at that moment; and a recorded withdrawal with nothing left, where the store lock could not be taken, answers `withdrawal-not-finished`. The next start finds nothing to do.
- A failure that is not a file failure is a generic `500` that names no file.

#### GET /api/v1/usage-history/export

The user's copy of everything stored, as a download: `200`, `application/json`, `Content-Disposition: attachment` with the file name `usage-history-export-YYYY-MM-DD.json`, where the date is the **local** date of the machine. The JSON is indented UTF-8 with the members `exportedAt` (UTC), `schemaVersion`, `consents` (the consent answers as written, `folderConfirmation` hashes included), `asideConsentFiles`, `rows`, `nameRows`, `unreadableStoreFiles` and `otherStoreFiles`. It holds neither the key of the folder hashes nor the project key salt. After a withdrawal of `usage-history` the `folderConfirmation` of earlier answers holds an empty `folders` list.

The export is available in every consent state and while a Clear is not finished or the stored index is unreadable: there is no refusal for those states. A file that cannot be read gives `409` with `code` `export-failed` and detail "The copy could not be made. A file could not be read."; it names no file.

#### POST /api/v1/usage-history/project-key

Starts a new project key: it writes a new key file while the usage history is given and no key file exists. It changes no consent answer, deletes nothing and keeps the Clear time. No body, no confirmation token: the choice is the screen's. It runs only when called.

| Answer | `code` | When |
|---|---|---|
| `200` `{ "result": "created" }` | | A new key was written. |
| `409` | `history-not-recording` | The usage history is not being recorded, so no key can be started. This is also the answer while writing is paused although `usageHistory` is `given`, so the code says "not recording" and a client tells the pause apart from the GET (`usageHistory` is `given` and `actions.newProjectKey.reason` is `history-not-recording`). Detail: "Usage history is not being recorded, so no project key can be started." |
| `409` | `clear-not-finished` | A Clear is not finished (its marker exists); the next start finishes it. The notice and hand steps of the Clear apply. Detail: "The Clear is not finished." |
| `409` | `project-key-present` | There is already a key that can be read, so there is nothing to replace. Detail: "There is already a project key." |
| `409` | `project-key-unreadable` | The key file exists and cannot be read. Replacing it would end the link between stored rows and their projects for good, so nothing is written. This route does not start a new key then: the action for an unreadable key is not part of this contract. A `salt.json` whose content shows that it is somebody else's does not count as the key file here: the route renames it and can answer `created`, although the GET reports `unreadable`. Detail: "The project key cannot be read, so no new key is started." |
| `409` | `clear-time-unreadable` | The file with the time of the last Clear cannot be read. A new key could bring back what the user cleared, so nothing is written. Detail: "The time of the last Clear cannot be read, so no new key is started." |
| `409` | `folder-not-restricted` | The history folder could not be limited to the user's account. Nothing is written. Detail: "The usage history folder could not be limited to your user account." |
| `409` | `project-key-failed` | A file could not be written. No key was started, and trying again is safe. Detail: "A file could not be written. No project key was started; trying again is safe." |

- Every refusal is a `409` with `application/problem+json`, a fixed `code` and a `detail` of developer text, never a path or a file name. These are the codes that `actions.newProjectKey.reason` uses.
- `available: true` in `actions.newProjectKey` of the GET is no promise: this route can still answer `folder-not-restricted` or `project-key-failed` (known only at the write), or any code when the state changed in between.
- A failure that is not a file failure is a generic `500` that names no file.

#### Codes of this resource

All `code` values are kebab-case and are constants in one place in the backend: `clear-not-finished`, `withdrawal-not-finished`, `clear-failed`, `export-failed`, `history-not-recording`, `project-key-present`, `project-key-unreadable`, `clear-time-unreadable`, `folder-not-restricted`, `project-key-failed`, `nothing-to-clear` (also the `result` of a DELETE), and of the consent PUT `text-outdated`, `already-given`, `consent-required`, `folder-confirmation-required`, `folder-not-confirmable`, `answer-not-saved`, `names-withdrawal-not-finished`, `withdrawal-not-saved`, `names-withdrawal-not-saved`, `withdrawal-not-saved-record-cannot-open`, `names-withdrawal-not-saved-record-cannot-open`, `withdrawal-not-saved-record-newer`, `names-withdrawal-not-saved-record-newer`, `record-cannot-open` and `record-newer`. The codes of the project key action serve as `actions.newProjectKey.reason` too, so one set of codes maps to one set of texts. The words the user sees belong to the screens, not to this contract. A code describes the setup, never the person.

## Ownership
- Backend agent owns: `apps/backend/**`, `Directory.*.props`, solution file, `docs/adr/**`, `scripts/**`, `.editorconfig`.
- Frontend agent owns: `apps/frontend/**`, `pnpm-workspace.yaml`, root `package.json` if needed.
- Neither edits this contract without telling the coordinator.
