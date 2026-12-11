# ADR-0022 – Show toast notifications from the tray and open them through a per-user protocol handler that reads the token at click time

## Status

Proposed (2026-12-11). Supersedes [ADR-0016](0016-launchers-hand-the-api-token-to-the-dashboard.md) once the owner accepts it; the ADR-0016 status line changes then, not before.

## Prologue (Summary)

In the context of Session Insights, a single-user tool whose dashboard is served on `127.0.0.1:5180` and protected by a local token, facing the need to show a Windows toast (for the disk watcher #349 and "a session is waiting for you" #408) that reaches the user when the browser is closed and opens the right dashboard page with a valid token, which ADR-0016 does not allow because it fixes the set of token-handing launchers, we decided for the tray showing the toast on a signal that it polls from one new authenticated loopback endpoint, and for a per-user protocol handler registered by Setup that reuses the launcher logic, reads the token at click time, accepts only an allow-listed page name and never puts the token in the toast, to achieve a toast whose click works even after a tray restart and whose token handling stays within ADR-0001 and ADR-0016, accepting up to about 15 seconds of latency, a link that any web page can invoke (bounded by the threat model below), no toast and no click path for source installs, and a new ADR that replaces ADR-0016.

## Discussion (Context)

The evidence is the investigation `docs/investigations/windows-notifications.md` (issue #356), which ran the Windows Runtime toast API from a process of the installed task shape and read the Microsoft Learn pages cited below. This ADR records the owner's decisions of 2026-12-11 (made in the planning session for #412; they are the owner's decisions, not facts verified here) and adds the threat model the investigation asked for.

What ADR-0016 decided and what changes:

- ADR-0016 (Accepted 2026-12-04) says the token reaches the dashboard only through the user's own launchers: the Start Menu launcher `start-session-insights.ps1` and the tray. It says `Read-ApiToken`, `Test-InstalledServerListening` and `Get-LaunchUrl` are identical in both launchers, with a test that asserts it, and that the launcher script is not copied into source installs.
- A protocol handler is a third launcher. A tray that polls an authenticated endpoint is an API client that sends the token on a timer. A registered custom scheme can be invoked by any web page. And source installs have no copy of the launcher, so their click path was undecided. Each of these breaks a sentence of ADR-0016, so a changed decision needs a new ADR that supersedes it (`.github/instructions/adr.instructions.md`). An amendment is not available: it needs an issue that explicitly asks for one.

Forces, constraints and facts:

- Server and tray run as Scheduled Tasks of the current user, in the interactive session, not elevated (`scripts/install-task.ps1`, `scripts/install-tray.ps1`, ADR-0004). Observed in the investigation: a toast from a process of this shape was accepted and stored by Windows. Not observed: the popup on screen and a click.
- Microsoft Learn: a desktop app shows a toast only if it has a shortcut in the Start menu that carries a `System.AppUserModel.ID`, and it must pass that AUMID to `CreateToastNotifier` on every call; Microsoft recommends creating the shortcut in the installer. Packaging (MSIX) is not required for that route.
- Microsoft Learn lists `Protocol` among the toast activation types ("Launch a different app using protocol activation"). Microsoft Learn also states that elevated apps are not supported for notifications; the tasks are not elevated.
- The tray polls `/health` every 15 s (`scripts/tray.ps1`, `$timer.Interval = 15000`) in a background runspace and already holds `Read-ApiToken`, `Test-InstalledServerListening` and `Get-LaunchUrl`. `/api/**` requires the header `X-Session-Insights-Token`; `/health` and static files are anonymous; Host and Origin are checked against a loopback allow-list on every request (`apps/backend/src/Web/Middleware/SecurityMiddleware.cs`).
- Setup is per user and needs no admin (`PrivilegesRequired=lowest`, ADR-0004). Inno Setup's `[Registry]` section with `Root: HKA` maps to HKCU in that mode and the `uninsdeletekey` flag removes the key at uninstall (Inno Setup documentation, `Example3.iss`).
- A toast's XML is handed to Windows and kept in the Action Center; Windows decides how long and where. `ToastNotification.ExpiresOnReboot` (Windows 10 version 1903 and later) makes a toast expire at reboot; it is the only retention control found. How long Windows otherwise keeps toast content on disk is unknown (`> TODO: confirm`).

Non-goals: a push channel to the tray; a notification package; snooze by Windows; toasts for source installs; the implementation (issue #413, which depends on this ADR); the content rules of individual features (#349, #408); changing the Host and Origin checks, the CSP or the token file location.

Options considered:

- **The server shows the toast directly.** It lost. It needs a spike that has not been done and a Windows target framework for the Web project, while the release build publishes `win-x64` self-contained on `ubuntu-24.04` (`.github/workflows/release.yml` calling `.github/workflows/package-release.yml`); whether that publish survives a Windows target framework is unknown (`> TODO: confirm`). It would also make the Web project Windows-only. Its one advantage, no signal path and no latency, does not outweigh that. The tray already owns the token and the click-time URL logic.
- **The tray handles the click in-process** (subscribes to the toast's `Activated` event and calls its own `Open-Dashboard`). It lost. The handler exists only while the tray runs, and every self-update restarts the tray (ADR-0005), so a toast left in the Action Center would have a dead link after a restart. Whether a WinRT event can be marshalled onto the tray's WinForms loop from PowerShell 5.1 was not tested.
- **A plain `http://127.0.0.1:5180/...` link in the toast.** It lost. The page would open without a token and show the "open from the Start Menu or the tray" message (ADR-0016, negative consequences).
- **The tray registers its own AUMID for source installs.** It lost. It would put a registry write in the tray, per user, outside Setup, for a path the owner does not use: the owner is the only developer and works from the installed version.
- **Copy the launcher script into source installs.** It lost. ADR-0016 forbids it, and this ADR keeps that rule.
- **Keep ADR-0016 unchanged.** It lost. Either no toast ships, or a toast ships with no click path to the right page (a toast that opens nothing useful), or an implementation contradicts an Accepted ADR. None of the three serves #349 or #408.
- **Amend ADR-0016.** It lost. The change is a new decision with a new threat, not a clarification, and an amendment needs an issue that explicitly asks for it.
- **A notification package** (the Windows Community Toolkit or the Windows App SDK notification libraries named in Microsoft Learn). It lost. It needs the owner's approval first (AGENTS.md), and nothing in this design needs it: PowerShell 5.1 called the Windows Runtime types in the probe.
- **The tray balloon** (`NotifyIcon.ShowBalloonTip`, already used for update messages). It lost. It is the legacy notification-area path, not an Action Center toast, so it has no stored entry, no actions and no click path of the kind needed; it was not tested.
- **System snooze in v1.** It lost. After a system snooze the app is told nothing, so a snoozed toast could reappear after the incident ended, and whether the app can remove a snoozed toast is unknown (`> TODO: confirm`). The app tracks the incident id and a per-session mute instead.

## Solution (Decision)

What we will do:

1. **Channel.** The tray shows the toast, from PowerShell 5.1 through the Windows Runtime, with no package. The server decides when a toast is due (it owns the live state and, for #408, the threshold). The tray learns of it by polling one new endpoint, `GET /api/notifications/pending` (the name is a proposal for #413), on the existing 15 s timer. The endpoint returns a short list of incident id, label, source and allow-listed page; it carries no transcript content, token or path.
2. **Click.** The toast uses protocol activation with a launch value of the form `<scheme>:open?page=<page>`. Setup registers the scheme per user under `HKCU\Software\Classes` (through `[Registry]` with `Root: HKA` and `uninsdeletekey`), pointing at a hidden `powershell.exe` (through `conhost.exe --headless`, as the Start Menu shortcut does) that runs the protocol entry point of the installed launcher logic. The scheme name is chosen in #413 and must not clash with a registered scheme (`> TODO: confirm`).
3. **The protocol entry point** validates the whole argument against a strict grammar, probes the server once, runs `Get-LaunchUrl`'s logic (installed-listener check, token read from the token file at that moment) and opens `http://127.0.0.1:<port>/<page>#token=<token>` through the .NET process API, exactly as ADR-0016 does for the Start Menu launcher. The page grammar is a closed allow-list of names that map to dashboard routes, plus `session/<id>` with a strict id pattern (no wider than `[A-Za-z0-9_-]`, at most 64 characters; `> TODO: confirm` against real session ids in #413 and #408). The initial names are the existing routes `sessions`, `settings` and `changelog`; the machine page named in the investigation has no route today (`> TODO: confirm` in #413). The port comes from the launcher's configuration, never from the argument. An argument that does not match opens nothing and exits quietly.
4. **Identity.** Setup adds `System.AppUserModel.ID` to the existing Start menu shortcut and the tray passes that AUMID to `CreateToastNotifier` on every call. Whether Inno Setup's `[Icons]` section sets it (an `AppUserModelID` parameter) is not verified here (`> TODO: confirm` in #413).
5. **Per incident.** `Tag` is a short hash of the incident id and `Group` the notification kind, so a repeat replaces the earlier toast. The tray remembers "already notified" in memory only and removes the toast when the incident ends. `ExpiresOnReboot` is set. No system snooze in v1.
6. **Off and blocked.** Notifications are off until the user turns them on (a global switch and a per-session mute, in the dashboard, which is #408's scope). The tray reads `ToastNotifier.Setting`; when it is not `Enabled` the dashboard says so. The in-app marker is always the fallback: a toast is never the only way to see a state.
7. **Source installs** (a repository checkout, no Setup) get no toast and no click path, only the in-app marker. The tray shows no toast when the Setup registration is absent.

What we will not do:

- Put the token, a transcript fragment, a prompt, a file content or a path in a toast, in a protocol argument, in the registry or in any log.
- Let the protocol argument carry a URL, host, port, query, fragment or path, or let the entry point do anything but open an allow-listed dashboard page. In particular it never starts or stops a task, never updates, mutes or deletes anything and never waits for the server.
- Show the toast from the server, handle the click in the tray process, add a notification package, add system snooze, give source installs a toast, a registered AUMID of their own or a copy of the launcher script.
- Add a push channel, or a write endpoint for acknowledging a toast.

Token handling (what ADR-0016 decided and still holds, restated so this ADR stands alone):

- The token lives in `%LOCALAPPDATA%\SessionInsights\token`, readable only by the current Windows user (ADR-0001). A launcher reads it only at the moment it opens a page.
- It reaches the dashboard only in the fragment of the `http://127.0.0.1:<port>/` address that a launcher opens through the .NET process API (`ProcessStartInfo.FileName`), never in a query string, a log, the `/health` poll or the startup probe, and never in a served page. The SPA keeps it in `sessionStorage`, removes it from the address and sends the `X-Session-Insights-Token` header. A 401 shows "Open Session Insights from the Start Menu or the tray icon". The doctrine exception for the hand-managed token extends ADR-0001's non-MSAL exception and is limited to this single-user, loopback-only tool.
- `token.v2` marks that the one-time reissue of ADR-0016 happened; nothing changes there.
- New here: the tray reads the token at each poll, uses it only as the `X-Session-Insights-Token` header of the request to the loopback endpoint (never in a URL) and does not keep it beyond the request or log it. The protocol entry point reads it only after the argument has been validated and the installed server is listening, and never writes it anywhere.

Launcher rules (replacing ADR-0016's):

- Three entry points read the token and open a page: `start-session-insights.ps1`, the tray and the protocol entry point. `Read-ApiToken`, `Test-InstalledServerListening` and `Get-LaunchUrl` stay identical in all of them, and the test that asserts this (`scripts/tests/launch-url.tests.ps1` or its successor) is extended to the third. Whether the protocol entry point is a mode of the existing script or a separate file is left to #413, provided that test holds and the entry point never starts tasks or waits. If the page grammar needs code that is not in those three functions, it is a fourth function asserted identical in the same way.
- The Start Menu launcher keeps ADR-0016's behaviour (start the tasks, wait up to 180 s, then open the page).
- The tray keeps its click-time URL from the last probe and the listener check, and opens the token-free startup page when the server is down. The protocol entry point behaves the same: with the server up and the installed server listening it opens the page with the token, otherwise it opens the token-free startup page, once, without waiting.
- Source installs have no Start Menu shortcut, no protocol registration and no copy of the launcher; they use the tray as before.

### Threat model: a protocol handler that any web page can invoke

Assets: the token and the user's own session data. The attacker is a web page (or any content that can open a link) in the user's browser; a process of the same Windows user can already read the token file and is outside this model, as in ADR-0001.

- **What the argument can do.** It selects one entry of a closed list of dashboard pages and, for `session/<id>`, one id that matches the strict pattern. The entry point matches the whole string against the grammar, so a URL, host, port, `..`, `?`, `#`, a second scheme or extra parameters do not match and open nothing. The entry point builds the address from the fixed loopback host and the port in its own configuration. It cannot open any address except a dashboard page on `127.0.0.1`, and every allow-listed page is a view: none changes state.
- **What it cannot do.** It cannot choose the host, the port or the path outside the list, cannot reach the token (the token is read after validation and only goes into the address that the process API opens), cannot make the entry point run a command (the argument is data, parsed with the grammar and never passed to a shell or `Invoke-Expression`), and cannot cause a state change.
- **Can a page make the browser open the dashboard on demand?** Yes. A page can navigate to the scheme, and then the browser or the OS passes it to the handler. Microsoft Learn says only that the user determines which app handles a scheme; whether the browsers in use (Edge, Chrome, Firefox) ask first and how the prompt reads is browser behaviour that was not tested here (`> TODO: confirm`). The result is that a new browser tab opens on the loopback dashboard. That tab is opened by the shell, not by the page, so the page has no handle on it; the same-origin policy and the Host and Origin checks keep the dashboard's data from the page (reasoned from ADR-0001, not tested). The impact is a nuisance (tab spam), not a data exposure. The entry point holds a single-instance mutex so simultaneous invocations collapse into one. A rate limit would need stored state and is not added (follow-up below).
- **Can a page probe whether the app is installed?** Possibly. A page can invoke the scheme and watch how the browser reacts (a prompt, an error, a focus change), which is a known technique for detecting a registered handler. The scheme name cannot hide the registration. What it reveals is "this user has Session Insights installed", with no data about sessions. We accept this and do not claim to prevent it. A page can also already touch `127.0.0.1:5180` from the browser; what the Host and Origin checks hide from a cross-site `no-cors` request is not re-tested here (`> TODO: confirm`).
- **Is a confirmation wanted?** Not one of our own in v1. The main path is clicking a toast, and a dialog on every click would defeat it; the entry point only opens a loopback page the user could open from the Start Menu, and the browser or OS has its own gate for external schemes (`> TODO: confirm` per browser). The decision flips if the allow-list ever gains a page that changes state: such a page needs a new ADR and a confirmation.
- **What the polled endpoint exposes and how it is authenticated.** `GET /api/notifications/pending` sits under `/api/**`, so it needs the same `X-Session-Insights-Token` header as every other API call, the same Host and Origin checks (403 for a foreign host or origin) and no CORS. It returns only the running user's own incidents: id, label, source, allow-listed page. It returns no transcript content, prompt text, file content, token or path. It is read-only: the tray's "already notified" state stays in the tray's memory, so no acknowledgement call exists. A caller without the token gets 401.
- **How the token is read at click time and why it is stored nowhere.** The entry point reads the token file when it is invoked and builds the address in memory. The toast XML, the protocol argument, the registry value and any log hold no token. Known limit, unchanged from ADR-0016: the address the browser is started with, token included, is in the browser's command line and may be kept in the browser's history.
- **When the server is not running.** A poll that fails or times out shows no toast and changes nothing. A click then opens the token-free startup page, which ends on the "open from the Start Menu or the tray" message once the server is up; the user clicks again. The entry point never starts the server: a page that can invoke the scheme must not be able to start processes.
- **A stale toast.** A toast left in the Action Center can be clicked after its incident ended or after a restart; the protocol handler still works (it needs no running tray). The page then shows the current state; a `session/<id>` page for a session that no longer exists must show a clear message (#413).

### Privacy limit (ADR-0017 and full GDPR)

- Own sessions only. The tray polls the user's own server and shows toasts only for that user's own sessions; nothing leaves the machine, no push service and no third-party request is involved, and no feature reads, compares or aggregates anyone else's transcripts.
- Data minimisation and purpose limitation. A toast carries a project label and the source, plus the incident id as the tag. No transcript content, prompt, file content, token or path appears in a toast, the protocol argument, the polled response or a log. A session title can derive from prompt text (`> TODO: confirm` how titles are derived), so until that is confirmed a toast uses the project label and the source, not the title, or generic wording; a feature that wants the title in a toast needs the owner's decision.
- Storage limitation. The app stores nothing new: the "already notified" memory is in the tray process only. Windows keeps toasts in the Action Center, and how long and where it keeps their content is unknown (`> TODO: confirm`); the app removes its toasts when the incident ends, sets `ExpiresOnReboot`, and the settings text for notifications says that Windows keeps notifications on its own terms.
- Transparency and consent. Notifications are opt-in, with one global off switch and a per-session mute, in the dashboard.
- Data subject rights. Nothing new is stored by the app, so access, deletion and portability are covered by the existing data (uninstall deletes the data folder, ADR-0004); uninstall also removes the protocol registration and the AUMID shortcut.

## Consequences (Results)

Positive:

- A toast click works even after a tray restart, because the handler needs no running process.
- The token still travels only in a fragment built by the user's own launchers; the toast, the argument and the registry never hold it.
- No package is added and the server stays free of Windows-only code.
- The implementation issue #413 can start once this ADR is accepted, and #349 and #408 can depend on it.

Negative:

- Latency of up to about 15 s from the incident to the toast (the poll shares the tray's 15 s timer). A threshold below that is not served by this design; #408 needs to know (owner: whoever scopes #408, trigger: before #408's threshold is set).
- The tray becomes an API client that sends the token on a timer. It runs as the same user that can read the token file, so no new trust boundary appears, but it is a new place that touches the token.
- Any web page can make the browser ask the OS to open the handler: a nuisance (tabs) and a weak signal that the app is installed. Owner: the owner. Trigger: reports of tab spam, then add a rate limit.
- If the tray is not running, no toast appears; if the server is down, a click opens the startup page.
- After a tray restart a still-open incident may be shown once more, because the "already notified" memory is lost; `Tag` replaces rather than stacks. Whether this is acceptable is for #413 to confirm.
- Source installs get no toast and no click path; the in-app marker is all they have.
- Windows may keep toast content in the Action Center for a time that is unknown to the app.

Follow-ups, each with an owner or a trigger:

- ADR-0016's status line changes to `Superseded by ADR-0022 (<date of acceptance>)` and the two ADRs link to each other. Owner: the owner, in the pull request that accepts this ADR or right after. It is not done in this pull request because this ADR is only Proposed, and a Superseded old ADR next to a Proposed replacement would leave no accepted decision. ADR-0001's status line refers to ADR-0016 for token delivery; it needs a matching update at the same time (`> TODO: confirm` with the owner, as it is another ADR).
- Implementation issue #413 (depends on this ADR): installer registration and the AUMID, the protocol entry point and its tests, the tray poll, the endpoint, the extended identical-code test, and the manual checks the investigation left open (popup on screen, click, same-`Tag` replace, Do Not Disturb, notifications off). Trigger: this ADR accepted.
- Confirm each `> TODO: confirm` above before the feature ships. Owner: #413.
- #408 uses the allow-listed `session/<id>` form and the latency limit above. Owner: whoever picks up #408.
