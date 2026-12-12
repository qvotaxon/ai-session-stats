# ADR-0016 – Launchers hand the API token to the dashboard through the URL fragment

## Status

Superseded by ADR-0022 (2026-12-12). See [ADR-0022](0022-show-toasts-from-the-tray-and-open-them-through-a-per-user-protocol-handler.md).

## Prologue (Summary)

In the context of Session Insights, a single-user tool that serves its dashboard on `127.0.0.1:5180` and protects `/api/**` with a local token, facing the choice of how the dashboard receives the local API token, we decided for the user's own launchers (the Start Menu shortcut and the tray) reading the token file and opening the dashboard at the http address with the token in the URL fragment, which the SPA keeps in `sessionStorage` and then removes from the address, to achieve that the token reaches the dashboard only through the user's own launchers, never in a served page, accepting that a dashboard opened by hand shows a message instead of data, and that the browser's own history may keep the launch address.

## Discussion (Context)

[ADR-0001](0001-loopback-token-instead-of-entra.md) decided loopback-only access with a local token. This ADR changes only how the token reaches the browser.

Forces:

- The token lives in `%LOCALAPPDATA%\SessionInsights\token`, readable only by the current Windows user. The user's own launchers run as that user and can read it.
- The dashboard is opened through a small, fixed set of paths: the Start Menu shortcut, the installer's post-install run (both through `start-session-insights.ps1`) and the tray (open, changelog and left-click).
- The Windows shell does not keep the fragment of a `file://` address when it opens one in the default browser (observed in Edge 158). It keeps the fragment of an `http://` address.
- The first start of a never-seen executable can take up to about three minutes (the updater already allows 180 s for this).
- The frontend doctrine treats hand-managed tokens in `sessionStorage` as a blocker and expects MSAL. ADR-0001 already records the non-MSAL exception for this tool.

Non-goals: rotating the token on every server start; changing the Host and Origin checks, the CSP or the API surface; making a hand-opened tab work without a launcher.

Options considered:

- The token in a meta tag of the served page. Superseded: the token is now handed over only by the user's own launchers.
- Forwarding the token through the `file://` startup page. It lost because the Windows shell does not keep its fragment.
- A query string. It lost because a query string reaches the server's request line and logs, and the token must appear only in a fragment.
- `localStorage`. It lost because it outlives the tab; `sessionStorage` is scoped to the origin and the tab, and a browser may write it to the user's browser profile for session restore and reopened tabs, the same profile the history limit below concerns.
- A server-set cookie. It lost because it needs a server-side hand-off endpoint and is sent on every request, which this design does not need.

## Solution (Decision)

What we will do:

- `start-session-insights.ps1` starts the tasks, hands the waiting to a hidden copy of itself, which polls `http://127.0.0.1:<port>/health` every 500 ms for up to 180 s (`-WaitSeconds`), and only then, once the process listening on `127.0.0.1:<port>` is the installed `SessionInsights.Web.exe`, reads the token file and opens `http://127.0.0.1:<port>/#token=<token>`, the same address it polled. If the server does not answer in time, or any other process listens on that address, it opens the token-free startup page.
- The tray builds the URL at click time from its last probe result and the same listener check: with the server up and the installed server listening it opens the same http address (the changelog opens `/changelog`); otherwise it opens the token-free startup page.
- The SPA captures the token from the fragment before the router reads the address, stores it in `sessionStorage`, removes the fragment, and sends the header on every API call. A 401 shows "Open Session Insights from the Start Menu or the tray icon".
- The served `index.html` no longer carries the token.
- A new token is issued once, on the first server start after this update, because the delivery changed. The server keeps a marker file `token.v2` next to the token; with the marker present it behaves as before. A token issued before this release is replaced once.
- Doctrine exception: the SPA keeps a hand-managed token in `sessionStorage`. The owner chose `sessionStorage` over `localStorage`; the exception extends ADR-0001's non-MSAL exception and is limited to this single-user, loopback-only tool.

What we will not do:

- Put the token in a query string, a log, the `/health` poll or the startup probe.
- Rotate the token on every start.
- Have the launchers parse `appsettings*.json` for a `DataRoot`.
- Copy the launcher script into source installs.

Implementation notes:

- A waiting launcher must not keep `{app}` as the current directory of any process it owns, so a self-update can move the folder. The Start Menu shortcut starts the launcher under `conhost.exe` with `{app}` as the working directory, and `conhost.exe` lives as long as the launcher. Chosen: the launcher restarts itself detached with a neutral working directory and exits, so the shortcut's `conhost.exe` ends; the detached instance waits and opens the URL.
- The launchers open the URL, token included, through the .NET process API (`ProcessStartInfo.FileName`) and never pass it as a command parameter. They write it nowhere else.
- The listener check (`Test-InstalledServerListening`) looks up the owning process of the `127.0.0.1:<port>` listener and compares its executable path with the installed server's. A missing listener, a path that cannot be read, a different path or a failed lookup counts as the server being down.
- `Read-ApiToken`, `Test-InstalledServerListening` and `Get-LaunchUrl` are identical in both launchers, and a test asserts that.

## Consequences (Results)

Positive:

- The served page carries no token; only the user's own launchers hand it over.
- The token stays out of every request line, server log and `update.log`.

Negative:

- Direct navigation to `http://127.0.0.1:5180` or `http://localhost:5180`, a bookmark or a hand-opened tab shows the message; a launcher is needed. After the update, tabs that are already open must be reopened from a launcher.
- Known limit: the browser may keep the launch address, token included, in the user's browser profile, which may be synced to the user's own browser account.
- Known limit: the browser's command line carries the launch address, and so the token, for as long as the browser process lives. Readers are processes of the same user, which can already read the token file, and administrators. The owner accepted this on 2026-12-04 after rejecting a one-time code or a clipboard hand-over as extra complexity for the threat model.
- On the first start after an install or update the Start Menu launcher can show nothing for up to 180 s. If the server answers later than that, the startup page opens and ends on the message, and the user opens the dashboard from the Start Menu or the tray once the server runs.
- A tray click while the server is down opens the token-free startup page, which ends on the message once the server is up; the user clicks the tray again.
- The launchers resolve the data root from `SessionInsights__DataRoot`, else `%LOCALAPPDATA%\SessionInsights`. A `DataRoot` set in `appsettings*.json` is not seen by them; no shipped file sets it.
- Source installs have no Start Menu shortcut and no copy of the launcher: they use the tray (`scripts\install-tray.ps1` or `update.ps1 -Tray`).
- A tab opened by hand, in a new tab, from a `target="_blank"` link, by middle-click or by ctrl-click opens without the token and shows the message; a launcher is needed. Observed in Edge 158 for all four, and in Firefox 161 for three of them.
- The check that the listening process is the installed server relies on the install folder being a per-user location writable only by that user, which is the default installer location.
- Launchers and server run as the same Windows user. When the listening process's path cannot be read (for example a server running elevated), a launcher click opens the startup page.

Follow-ups:

- Launchers and the Vite proxy honour an appsettings `DataRoot` as the server does. Trigger: a user reports the message from a launcher with such a setting.
- Check the tray self-update path on the first release that carries this change. Owner, after that release.
