# ADR-0024 – Check for updates in the server and start the verified update from the dashboard or the tray

## Status

Accepted (2026-12-16)

## Prologue (Summary)

In the context of keeping installed copies of Session Insights up to date and letting users see on the dashboard that a newer version exists, facing a design in which only the tray asks GitHub and only the tray starts the updater (ADR-0005), we decided for a server that is the only component asking GitHub for the latest stable release, a tray that shows the server's result through two anonymous loopback endpoints and still starts the update, and a dashboard that shows the same result and can start the same verified update through an authenticated endpoint, to achieve one checker and one set of offer rules, with the update reachable where the user already is, accepting a small anonymous POST surface on loopback, a window of up to ten minutes in which new report and Evolve runs are refused after an update start that does not proceed, and a registry value the tray uses to notify once.

## Discussion (Context)

This ADR supersedes [ADR-0005](0005-tray-self-update.md). It supplements ADR-0015 (provenance is verified and pinned to the tag's commit) and ADR-0019 (the updater refuses a release that is not newer than the installed one, and an archive whose version differs from the requested tag) and changes neither.

What ADR-0005 decided and this ADR keeps:

- The check covers stable releases only: no previews offered and no downgrades. A preview of X.Y.Z may update to the stable X.Y.Z or a newer stable version.
- The installed version stays visible when the check fails, and the remote error is shown separately.
- A release is offered only when its three assets are uploaded.
- The updater runs from a copy in the temporary folder, in an on-demand scheduled task of the current user, with the update lock, tray stop and restore, rollback and the logs, all unchanged.

Forces:

- Only the tray asks GitHub today, so a user who does not look at the tray never sees that a newer version exists.
- The dashboard cannot ask GitHub itself: the browser makes no request to a third-party host, and one checker keeps the use of GitHub's unauthenticated rate limit (60 requests an hour per address) low.
- The tray must keep behaving for the user as it does now, and the tray's tests of the update rules move to the server's tests together with the rules (the owner agreed in #479).
- The server and the tray run as scheduled tasks of the current user, in the interactive session, not elevated (ADR-0022). A spike with a real server build showed that a child process of the server can register and start an on-demand task as the current user with limited rights, and remove it again.
- The tray's notification after an automatic check needs a place to remember the last notified tag. A file read in the tray trips `launch-url.tests.ps1`, which treats file readers as token sources, and memory alone would notify again after each restart.
- Non-goals: moving the tray's own start route onto the new script (a follow-up), refusing a tray start during active runs (it would need an authenticated call), and blocking a dashboard update while a harness plugin update runs (the owner decided no).

Options considered:

- Tray posts to an authenticated endpoint: rejected, because the tray has no business holding the API token. The owner chose a hardened anonymous POST.
- The tray keeps checking GitHub and the dashboard asks the tray: rejected, two checkers and two copies of the rules.
- A request file the tray reads: rejected, a file read in the tray is what `launch-url.tests.ps1` guards against, and it evades that guard instead of satisfying it.
- A GitHub call for every live request: rejected, it can exhaust the rate limit.
- Task Scheduler COM from C#, or the server starting the updater as its own child: rejected. A child of the server is stopped when the updater stops the server; a separate on-demand task is not.
- Server-side "notified" state for the tray: rejected, it needs a side effect on an anonymous GET, or an anonymous POST that another local user could use to suppress the tray's notifications.
- Windows notification history as the store: rejected, it depends on #413 and the user can clear it.
- "Continue anyway" during a running report or Evolve run: rejected by the owner.
- Splitting the dashboard start into its own ADR: not done, because the check and the start share the endpoints, the rules and the threat note; a reviewer who reads it as a separate decision can move it to ADR-0025.

## Solution (Decision)

**The server checks.**

- `AppUpdates` in the server asks GitHub for the latest stable release at startup and every four hours, applies the offer rules above, and keeps the last good result with the error held separately. It runs only on an installed copy; a source install makes no GitHub request and reports `source-install`.
- `CheckNow()` serves the timer and every live request, from the dashboard or the tray. It joins a running check. It makes no GitHub call within 15 minutes of the last completed attempt, and returns the existing result instead. A failed attempt also starts the interval, and a rate limit extends it to GitHub's reset time. The interval is measured on a monotonic clock, so changing the system clock changes nothing. The check runs on a server-owned cancellation token: a caller that leaves does not cancel it.
- The tray and the browser never ask GitHub for the update check.

**Two anonymous endpoints on loopback, outside `/api`** (so the Host and Origin checks apply):

- `GET /update-status` returns only `currentVersion`, `latestVersion`, `latestTag`, `available` and `error`, where `error` is a fixed code (`none`, `not-checked`, `rate-limited`, `not-ready`, `unreachable`, `invalid-release`, `source-install`). It has no side effects, returns no check time, token, session data, path or body text, and sends `Cache-Control: no-store`. The names of the routes are final at implementation.
- `POST /update-status/check` is the tray's live check. It requires the header `X-Session-Insights-Client: tray` (else 400), accepts a missing or zero `Content-Length` and a body of none, runs `CheckNow()`, and returns the GET's fields plus `fresh`, without a check time.

Why this is safe enough:

| Who or what | Result |
|---|---|
| A page on another site | The GET cannot be read without CORS, and `nosniff` stops a script include. The POST gets 403 for a foreign or `null` Origin, and a custom header cannot be sent cross-site without a preflight that the server does not allow (there is no CORS registration). |
| DNS rebinding | The Host check returns 403 before every endpoint. |
| A remote machine | Kestrel listens only on loopback. |
| A page on another loopback port | The Origin check compares the host name only, so it passes. The custom header and the absence of CORS remain, and tests pin both. |
| Another local Windows user | Can read public version information and start at most a few checks an hour (the interval allows four). They could exhaust GitHub's per-address limit directly anyway. The owner accepted this residual risk. |
| A forged answer from another process on the port while the server is down | At worst a misleading tray item. The updater verifies provenance, version and archive (ADR-0015, ADR-0019). The tray also checks that the listener is the installed server before it stores a tag or notifies. |

The tray validates every answer strictly: version and tag patterns, and `available` only when `currentVersion` equals its own `/version` answer. The tray holds no copy of the rule "newer than installed".

**The tray** behaves for the user as before: the installed version in the menu, "Update to vX.Y.Z" when available, the same notification after a manual check, and the update from the tray. Its "Check for updates" runs a live check through the POST. Its automatic read is a local GET every 15 minutes, so a version the server found reaches it within 15 minutes. After an automatic read it notifies once per available tag, and remembers the tag in the per-user registry value `HKCU\Software\SessionInsights\Tray` → `LastNotifiedUpdateTag`, validated on read, with a fall-back to memory when the registry cannot be read or written. The value is a public release tag, not personal data. Uninstall removes it, because the README promises that uninstalling removes what Session Insights added; the storage-limitation rule of the GDPR is not the reason. `scripts/uninstall-task.ps1` removes the value in its branch without `-KeepClaudeProtection`, and an updater run, which uses the other branch, leaves it in place. A failure to remove it is logged without a path and never stops the uninstall.

**The dashboard** shows the installed and available versions, can run a live check, and can start the update through `POST /api/v1/app/update` with `{ "tag": "vX.Y.Z" }`, which needs the API token like every `/api` route.

- The endpoint returns 202 after it has accepted the start, 400 for a tag that does not match `vX.Y.Z`, and 409 with a fixed text when: it is a source install, nothing is available or the tag is not the cached latest tag, a start is already running, or a report or Evolve run is active ("Update when it has finished"; there is no "continue anyway").
- A script shipped in the app folder, `start-update.ps1`, does what the tray's click handler does: it validates the tag, copies the installed updater to the temporary folder, and registers and starts the on-demand task as the current user, `Interactive` and `Limited`, so there is no elevation. The server runs it through its process runner with an argument list, on a server-owned token with a time limit of 60 seconds. The install path and the port come from the server, never from the request. The tray keeps its own copy of the start route for now.
- From the 202, the server refuses new report and Evolve starts with 409 ("An update is starting. Try again in a few minutes."), until the server stops or after 10 minutes, whichever comes first. If the updater refuses before it stops the server (ADR-0019), new runs therefore stay blocked for up to 10 minutes. This residual risk is accepted because the gate is simple.
- A second start gets 409 while the flag is set. The flag clears when the script exits non-zero or after 10 minutes. A failed task start unregisters the task and deletes the temporary updater copy.
- A start from the tray is invisible to the server. The updater's `update.lock` refuses a second concurrent update.

Threat note for the dashboard start:

- CSRF: the token is a custom header; there are no cookies and no CORS.
- DNS rebinding: a wrong Host gets 403.
- Injection: the tag is the only input, checked against a pattern and against equality with the cached tag, and passed as an argument list.
- An unverified or older release: the updater's own checks apply (ADR-0015, ADR-0019). A token holder can only start the update to the current latest verified release, once.
- Cross-site scripting: the existing content security policy, and no third-party scripts.
- No elevation. Malware running as the same user is out of scope.
- The server logs one line without paths, and the updater writes `update.log`.

What we will not do: add a second checker, let the browser or the tray ask GitHub for the update check, store a notification state on the server, or offer an update during an active run.

ADR-0019 ends with a follow-up that asks whether the tray should reuse the updater's check instead of keeping its own copy of the rule "newer than installed", and names the owner as decider. The owner decided: after this change the rule lives in two copies, the server's check (C#) and the updater (PowerShell), and the tray holds none. The two are kept in step by the shared test file `scripts/tests/update-version-vectors.json`, which the server's tests and the updater's tests both read, so a change to one that the other does not follow fails a test. ADR-0019 itself is unchanged.

## Consequences (Results)

- Positive: one checker and one rule set; the dashboard shows that an update exists; the update can start from the dashboard or the tray; the tray notifies once per new version.
- Positive: the rules have one set of tests, on the server, with a shared version-vector file that the updater's tests also read.
- Negative: a small anonymous POST on loopback that starts at most a check capped by the interval. Owner of the residual risk: the repository owner, who accepted it. Trigger to revisit: a second use of the anonymous surface, or an authenticated tray call becoming available.
- Negative: after an early updater refusal, new report and Evolve runs are refused for up to 10 minutes. Trigger to revisit: a way for the updater to report an early refusal to the server.
- Negative: a registry value outside the data folder. The README names it under what is stored outside the data folder. Uninstall removes it (see Solution). Owner: the author of any later change to the value's name, who changes the uninstall script in the same pull request.
- Negative: the "newer than installed" rule lives in two copies, in C# and in PowerShell. Owner: the author of a change to the version format or the rule, who changes both and the shared vector file in the same pull request. Trigger to revisit: a third consumer of the rule.
- Follow-up: the tray's start route moves onto `start-update.ps1`. Owner: the repository owner; trigger: its own issue after this change merges.
- Follow-up: the tray's start route refuses during active runs, which needs an authenticated call. Trigger: its own issue.
- Follow-up: the README network section and the user guide describe the server's check, the live checks and the dashboard update (part of #479).
