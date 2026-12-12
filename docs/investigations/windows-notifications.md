# Investigation: Windows notifications from Session Insights

- Status: Research done. The owner took the decisions below on 2026-12-11; they are recorded in #412 (the ADR that supersedes ADR-0016) and #413 (the implementation), see "Owner decisions". The owner amended acceptance criterion 1 of #356: this investigation owes evidence that Windows accepts and stores a toast from a process of the installed task shape (done, see "Method and evidence"). Not observed here, and left to the implementation issue that follows: the toast shown on screen, the click, Tag replace, Do Not Disturb, and `Setting` with a registered AppUserModelID.
- Date: 2026-12-11
- Issue: qvotaxon/ai-session-stats#356
- Epic: qvotaxon/ai-session-stats#247
- Depends on: none
- Feeds: #349 (disk watcher) and #408 (notify when a session waits for input)
- Scope: read-only investigation. No product code changes, no package added. Throwaway probes only, all removed again.

## Goal

Features such as the disk watcher (#349) and "a session is waiting for you" (#408) must reach the user when the browser is closed. (The open "sound" channel question in #408 is out of scope here; this investigation does not cover it.) This investigation finds out which process can show a Windows notification, how a click opens the dashboard on the right page with a valid token (ADR-0016), what Windows offers for snooze and for Focus or Do Not Disturb, and what it costs.

## Method and evidence

Evidence is marked as one of:

- **Run**: executed on a Windows 11 machine where Session Insights runs from its Scheduled Tasks (`SessionInsights` and `SessionInsightsTray`).
- **Docs**: read on Microsoft Learn in this session, not reproduced.
- **Repo**: read in this repository.
- **Unknown**: not established. Each is listed again under "Unknowns" below.

The throwaway probe was a PowerShell 5.1 script that called the Windows Runtime toast API with a made-up AppUserModelID (AUMID), and a throwaway Scheduled Task (same principal shape as the installed tasks: the current user, `Interactive` logon, `Limited` run level) that ran the same script. The installed tasks were not changed. The probe task and its registry key were deleted afterwards and verified gone.

## Answers to the questions

### 1. In which session and context does the server run, and can it show a toast?

- **Repo.** `scripts/install-task.ps1` registers the server task with `New-ScheduledTaskPrincipal -UserId <current user> -LogonType Interactive -RunLevel Limited`, trigger "at logon", action `conhost.exe --headless SessionInsights.Web.exe`. `scripts/install-tray.ps1` and the tray's own update task use the same principal shape. ADR-0004 makes the install per-user and no-admin.
- **Run.** The running server process is in session 1, the interactive desktop session of the user, not session 0. It is not elevated. The tray runs the same way (`powershell.exe -STA`, hidden).
- **Run.** From a process of exactly this shape (the throwaway task) the toast API accepted a toast: `ToastNotifier.Setting` returned `Enabled`, `Show` raised no exception, and the toast was in the app's Action Center history (`ToastNotificationManager.History.GetHistory` returned 1). The same script started directly from a shell behaved the same, except that it printed an empty `Setting` (unexplained, see Unknowns).
- **Docs.** Notifications for elevated (admin) apps are not supported. The server and tray are not elevated, so this does not apply.
- **Not observed.** The agent cannot see the screen, so "the popup appeared on screen" is not evidenced by this run, only "Windows accepted and stored the toast". Confirming the popup by eye is left to the implementation issue (see "Next step").

So yes, as far as tested: Windows accepts and stores a toast from a process in this context; display on screen is left to the implementation issue. A source install (no Setup) works the same way; both launch paths use the same principal.

### 2. Which process should show it, and what does each need?

All options need an AUMID.

- **Docs, two positions.** The older pages (written for Windows 8) say a desktop app needs a Start menu or Apps-list shortcut that carries a `System.AppUserModel.ID`, and that the AUMID must be passed to `CreateToastNotifier` on every call, otherwise the toast is not displayed; they recommend creating the shortcut in the installer, not in the app ([How to enable desktop toast notifications through an AppUserModelID](https://learn.microsoft.com/windows/win32/shell/enable-desktop-toast-with-appusermodelid), [ToastNotificationManager remarks](https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotificationmanager)). Current pages say the shortcut is no longer a requirement for the libraries: the Community Toolkit marks its old helper obsolete and says of `ToastNotificationManagerCompat` that "for Win32 apps, it no longer requires a Start menu shortcut" ([DesktopNotificationManagerCompat](https://learn.microsoft.com/dotnet/api/microsoft.toolkit.uwp.notifications.desktopnotificationmanagercompat?view=win-comm-toolkit-dotnet-7.1), [ToastNotificationManagerCompat](https://learn.microsoft.com/dotnet/api/microsoft.toolkit.uwp.notifications.toastnotificationmanagercompat?view=win-comm-toolkit-dotnet-7.1)), and for the Windows App SDK `AppNotificationManager.Register()` on an unpackaged app sets up the COM registration, so no manual AUMID is needed ([Use app notifications with a .NET app](https://learn.microsoft.com/windows/apps/develop/notifications/app-notifications/app-notifications-dotnet#register-for-app-notifications), [Windows notifications overview](https://learn.microsoft.com/windows/apps/develop/notifications/)). Both libraries are packages, so they are option C below and not recommended. The raw WinRT path this design uses is documented only by the older pages; whether it needs the shortcut today was not established. Packaging (MSIX) is not required on either path.
- **Repo.** Setup already creates a Start menu shortcut (`{autoprograms}\Session Insights`, `scripts/installer/SessionInsights.iss`) but with no AUMID property. Source installs have no shortcut (ADR-0016).
- **Run.** A made-up AUMID registered only under `HKCU\Software\Classes\AppUserModelId\<id>` (a `DisplayName` value, no shortcut) was also accepted by the platform (history count 1). The older Learn pages say a shortcut is required and the current library pages say it is not (see the first bullet); this run shows the registry route is accepted, but it does not show the popup is displayed, so it is not yet a basis for a design. It is a candidate for source installs, to be verified in #413. An unregistered AUMID also reported `Setting = Enabled`, so `Setting` cannot tell you the registration is missing. Not tested: whether an unregistered AUMID displays.

| Option | Needs | For | Against |
| --- | --- | --- | --- |
| A. Tray shows the toast on a signal from the server | AUMID shortcut (Setup) or registry entry; a signal channel server to tray; tray PowerShell 5.1 calls WinRT (worked in the probe, no package) | The tray is per user, always in the interactive session, already reads the token and already builds the click-time URL (ADR-0016). The server stays free of Windows-only code. No new package. | Two processes. A signal path to design. Latency up to the tray's poll interval (15 s today, `scripts/tray.ps1`). If the tray is not running there is no toast. |
| B. Server shows the toast | AUMID; the server project targets a Windows TFM (`net10.0-windows10.0.<sdk>`) for the WinRT projection | One process, no signal path, instant. | Not tested here. Makes the Web project Windows-only. **Repo:** PR CI (`.github/workflows/ci.yml`, `backend` job) builds and tests on `windows-2025`, but release packaging (`.github/workflows/release.yml` calling `.github/workflows/package-release.yml`, for releases and release-please preview builds) runs `dotnet publish` of the Web project with `--runtime win-x64 --self-contained true` on `ubuntu-24.04`. Option B must first check that this publish still works with a Windows target framework, or move that job to a Windows runner. The server cannot build a token URL at click time (see 3). Unknown whether the toolkit-free WinRT projection works as expected in this self-contained build. |
| C. Third-party library or Windows App SDK notifications | An npm or NuGet package | Handles activation and registration for you. | A package needs owner approval (AGENTS.md). Not needed for the design below. |
| D. Tray balloon (`NotifyIcon.ShowBalloonTip`, already used for update messages in `scripts/tray.ps1`) | Nothing new | Zero new work, no AUMID. | **Docs:** the notification-area balloon is the legacy path, with no actions or snooze, and the click only fires while the tray is running. Where it ends up differs by Windows version: on Windows 11 a balloon is transient and is not kept in the Notification Center after it times out or is dismissed, while on Windows 10 balloons are shown as banners that stay in the Notification Center until dismissed ([Shell_NotifyIconW remarks](https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shell_notifyiconw#remarks)). Not tested here. |

**Recommendation: option A.** It reuses the process that already owns the launcher logic and the token, and it adds no package.

### 3. How does a click open the right page with a valid token?

- **Repo.** The port is configuration (`SessionInsights:Port`, default 5180) and Kestrel listens on that fixed port (`Program.cs`); nothing in the code picks another port at random. Both launchers take `-Port 5180` as a parameter and build the address at click time from a probe and a listener check (`Get-LaunchUrl`, ADR-0016). A restart of the server does not change the port. Whether a busy port makes the server fail or fall back was not tested.
- **The token must not be in the toast.** The token travels only in a URL fragment built by the user's own launchers (ADR-0016). A toast's XML (including a `launch` URL) is handed to Windows and kept in the Action Center history. Putting `#token=...` there would copy the token to a place ADR-0016 deliberately avoids. **Docs:** local toasts expire after three days by default, which is also the maximum, and Microsoft recommends an explicit expiration ([Choose a notification delivery method](https://learn.microsoft.com/windows/apps/develop/notifications/choosing-a-notification-delivery-method#local-notifications)). **Unknown:** where on disk Windows stores toast content; treat it as outside the app's control, and set an explicit short expiration (see "Recommended design").
- **A plain `http://127.0.0.1:5180/...` link is not enough.** The page opens without a token and shows the "open Session Insights from the Start Menu or the tray" message (ADR-0016, negative consequences).

Options for the click:

1. **Per-user protocol handler (recommended).** The toast uses `activationType="protocol"` with a launch value such as `session-insights:open?page=machine`. Setup registers the scheme under `HKCU\Software\Classes` (no admin), pointing at a launcher script. The launcher runs at click time, probes the server, runs the existing `Get-LaunchUrl` logic (installed-listener check, token read from the user's token file) and opens `http://127.0.0.1:<port>/<page>#token=...` through the process API, exactly like the Start menu shortcut. It works even if the tray has since been restarted, because it needs no running process. Protocol activation as a toast action type is **Docs** (App notification content). Cost: a new HKCU registration in the installer, installer cleanup on uninstall, and a launcher that accepts a page argument. **Risk (Repo reasoning, not tested):** any web page can invoke a registered custom scheme, so the launcher must accept only an allow-list of page names (for example `machine`, `session/<id>` with a strict id pattern) and must never take a URL or a host from the argument. No token and no transcript content ever travels in the argument. The allow-list is only the second line: before it runs, the registered command line passes an externally influenced link to the launcher's argument parsing, so how that hand-off is built is part of the threat model (see "ADR-0016 must change first").
2. **Tray handles the click in-process.** The tray subscribes to the toast's `Activated` event and calls its own `Open-Dashboard`. **Docs:** a desktop app must at least subscribe to `Activated`. Cost: the handler exists only while the tray runs, so clicking a toast left in the Action Center after a tray restart (every self-update restarts it) does nothing useful. **Unknown:** what Windows does then, and whether a WinRT event handler can be marshalled onto the tray's WinForms message loop reliably from PowerShell 5.1. Not tested.
3. **Plain http link**: rejected, see above.

### 4. Snooze and "one notification per incident"

- **Docs.** Windows can handle snooze itself. With `scenario="reminder"` (the toast stays on screen until dismissed; the Toast XML schema says it "will be silently ignored unless there's a toast button action that activates in background", and the content article says at least one button is needed; whether the system snooze action counts as such a button is **Unknown**), a `<action activationType="system" arguments="snooze">` button plus an optional selection box of minute values, the system re-shows the toast after the chosen interval without any app code. A `dismiss` system action works the same way. Up to five buttons and five inputs.
- **Docs.** `ToastNotification.Tag` (unique within a `Group`, up to 64 characters on current Windows) identifies a toast: showing a new toast with the same tag and group replaces the earlier one instead of stacking. I did not re-check the replace behaviour by running it. `ToastNotificationHistory.Remove`/`Clear` take a toast out of the Action Center (Clear was **Run** in the probe).
- **The app must track:** the incident identity (for #408, session id plus the moment the session entered the waiting state), whether that incident was already notified, an opt-in setting, a per-session mute, and a global off switch. Windows does not know any of these. One notification per incident means: derive the tag from the incident id, show once, remember "notified", and clear the toast when the incident ends (the session resumes or ends). **Design requirement:** the "notified" state must survive a tray restart. The tray restarts at every logon and every self-update, and a replacement with the same `Tag` and `Group` is always sent and can pop up again unless `SuppressPopup` is set ([replace against update](https://learn.microsoft.com/windows/apps/develop/notifications/app-notifications/app-notifications-progress-bar#update-or-replace-a-notification)), so tray memory alone breaks "one notification per incident" after a restart. Either rebuild the set from the toast history at tray start (`ToastNotificationHistory.GetHistory` lists the app's toasts still in the Action Center, [GetHistory](https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotificationhistory.gethistory?view=winrt-28000); for a desktop app the overload `GetHistory(applicationId)`, which takes the app's AUMID, is the one to use, but Learn names that parameter `applicationId` and describes it as a "tag label", so what to pass is to be checked in #413), or keep the flag on the server, which already owns the incident. Neither was tried here.
- **System snooze caveat.** After a system snooze the app is not told. If the waiting state ends during the snooze, the snoozed toast may still reappear. **Unknown:** whether the app can remove a snoozed (not yet re-shown) toast; test before relying on it. The simpler design is to use no system snooze, to let the toast expire, and to offer "mute this session" in the dashboard instead.

### 5. Focus assist, Do Not Disturb, and notifications turned off

- **Docs.** While Do Not Disturb (Windows 11) or Focus assist (Windows 10) is on, toasts are suppressed and go straight to the notification center without a popup or sound. Alarms and VoIP calls are exempt. A toast with `scenario="urgent"` can break through if the user allowed it for the app, and that scenario needs a recent Windows 11 build; this is the user's choice and the app should not depend on it.
- **Docs.** `ToastNotifier.Setting` reports `DisabledForApplication` (user turned notifications off for the app), `DisabledForUser`, `DisabledByGroupPolicy` (group policy overrides the user's choice) or `DisabledByManifest` (packaged apps only), else `Enabled`. So the app can detect "notifications for this app are off" and tell the user (an in-app note, for example on the Settings page).
- **Run, limits of that check.** `Setting` returned `Enabled` for a made-up unregistered AUMID, so it does not detect a missing registration. Test with a real registered AUMID after the setup change.
- **Docs.** Learn documents a way to detect an active Windows 11 Focus session (`FocusSessionManager.IsFocusActive`, needs Windows SDK 26100 and `IsSupported`; not run here, availability undecided, see below), but Learn states a focus session is **not** the same as Do Not Disturb: DND can be on independently. **Docs:** `ToastNotificationManagerForUser.NotificationMode` (`Unrestricted`, `PriorityOnly`, `AlarmsOnly`) with the `NotificationModeChanged` event is documented as the notification mode that determines which notifications are shown, with `PriorityOnly` described as similar to Do Not Disturb ([NotificationMode](https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotificationmanagerforuser.notificationmode?view=winrt-28000), [ToastNotificationMode](https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotificationmode?view=winrt-28000)). Both it and `FocusSessionManager` carry the same Learn label (introduced in 10.0.23504.0, Windows 11 Insider Preview, `UniversalApiContract` v15), so they get the same treatment here: documented, not run, and to be guarded at runtime with an API presence check before use; neither is treated as available or unavailable on released builds until #413 runs it. If `NotificationMode` works it lets the tray detect Do Not Disturb. The in-app marker stays the fallback either way.
- **Consequence.** The app cannot reliably know that a toast was delivered silently. The dashboard marker (#408's in-app part) is the fallback that always works. A toast must therefore never be the only way to see a state.
- **Run.** The machine's own focus or DND state during the probe was not recorded; no suppression behaviour was observed.

### 6. Does this add a package?

- Option A (recommended) adds **no package**: the tray calls the Windows Runtime types from PowerShell 5.1, as the probe did, and the installer change uses Inno Setup (already pinned, ADR-0004).
- Option B needs a Windows TFM for the Web project, **no package** expected but not tested.
- Option C (a notification library, for example the Windows Community Toolkit or Windows App SDK notification packages named in the Learn articles; Learn marks the Toolkit's original notifications component as archived and points to the Windows App SDK for WinUI 3, [Notifications Overview (Archived)](https://learn.microsoft.com/dotnet/communitytoolkit/archive/windows/notificationsoverview), while the `ToastNotificationManagerCompat` API pages cited in section 2 are still published) **adds a package** and needs owner approval first. Not recommended: nothing in this design needs it.

## Privacy review (ADR-0017 and GDPR)

- Own sessions only: the signal carries only the running user's own session state; nothing leaves the machine. No push service and no third-party runtime request: toasts are the local Windows API, and the probe made no network call.
- Data minimisation and purpose limitation: the payload of a toast is limited to the project label (the leaf folder name of the working directory, not a path), the source (Claude or Copilot) and neutral text. It must not contain a prompt, transcript text, file contents, the token or a path. The session title is excluded unless it is proven not to derive from a prompt: **Repo:** `ClaudeSessionReader.cs` falls back to the first human message when no custom or generated (`aiTitle`) title exists, and `CopilotSessionReader.cs` falls back to the first user message, so a title is often prompt text, and a generated title is not shown to be free of it. The project label is the leaf folder name (`Project`, `CopilotSessionReader.LeafOf`). (#408's own rule allows "title or project label"; this investigation narrows it for the toast.) The click argument is an allow-listed page name and an id.
- Lock screen: toasts can be shown on the lock screen unless the user or an administrator turns that off ([Policy CSP ADMX_WPN, NoLockScreenToastNotification](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-wpn#nolockscreentoastnotification); not configured means lock-screen toasts are enabled). The neutral payload above is what keeps this acceptable; say it in the notification settings text.
- Storage limitation: the app clears the toast when the incident ends (`ToastNotificationHistory.Remove` or `Clear`), which is the measure that limits retention, and also sets an explicit short `ExpirationTime` (the end of the incident at the latest, never the three-day default), although it is not documented for the WinRT API that this removes the toast from the Action Center (see design step 5). Windows keeps toasts in its own Action Center history under the user's profile for up to three days ([Choose a notification delivery method](https://learn.microsoft.com/windows/apps/develop/notifications/choosing-a-notification-delivery-method#local-notifications)); **Unknown:** where on disk it keeps toast content and whether an expired toast is removed there too. Say this in the notification settings text. The "already notified" state is a separate matter, see section 4: it must survive a tray restart without a new store of transcript data (rebuilt from toast history, or kept as a flag on the server).
- Data subject rights: nothing new is stored by the app, so access, deletion and portability are already covered by the existing data (uninstall deletes the data folder, ADR-0004).
- Consent: opt-in, with an easy off switch (#408).

## Recommended design

1. **Channel.** The tray shows the toast (PowerShell 5.1, Windows Runtime, no package).
2. **Identity.** Setup adds `System.AppUserModel.ID` to the existing Start menu shortcut (Inno Setup supports it, `AppUserModelID` in `[Icons]`; **not verified here**; the shortcut is the older documented route, and current Learn pages say the libraries no longer need it, see section 2). Source installs without Setup get no toast and no click path, only the in-app marker (owner decision, #412 and #413).
3. **Signal.** The server decides (it owns the live state from #256 and the threshold from #408). The tray polls one new authenticated loopback endpoint, using the token file it already reads, for "pending notifications" (incident id, label, source, page). The tray already polls `/health` every 15 s; the notification poll can share the timer. Local only, no push. A longer delay (up to 15 s) is acceptable for "waiting more than a minute".
4. **Click.** Protocol handler registered by Setup that reuses `Get-LaunchUrl`; allow-listed pages; token resolved at click time. The threat model must also cover the hand-off from the registered command line to the launcher's argument parsing (see "ADR-0016 must change first").
5. **Per incident.** `Tag` = a short hash of the incident id, `Group` = the notification kind; replace instead of stack; no system snooze in v1. Clear the toast when the incident ends (`ToastNotificationHistory.Remove` or `Clear`; `Clear` was run in the probe): that is the measure that limits retention. Also set an explicit short `ExpirationTime` on every toast (the end of the incident at the latest); local toasts otherwise expire after three days ([Choose a notification delivery method](https://learn.microsoft.com/windows/apps/develop/notifications/choosing-a-notification-delivery-method#local-notifications)). The WinRT [ToastNotification.ExpirationTime](https://learn.microsoft.com/uwp/api/windows.ui.notifications.toastnotification.expirationtime?view=winrt-28000) page says only that it is the time after which a toast should not be displayed, and mentions removal from the Action Center for Windows Phone 8.x only. The page that documents removal at expiration, [Remove app notifications](https://learn.microsoft.com/windows/apps/develop/notifications/app-notifications/manage-app-notifications#set-an-expiration-time), is about the Windows App SDK `AppNotification.Expiration`, not the WinRT API used here. So whether `ExpirationTime` removes the toast from the Action Center for an unpackaged desktop app is unknown (see Unknowns). The "notified" state must survive a tray restart: rebuild it from the toast history at tray start, or keep the flag on the server (see section 4).
6. **Blocked or off.** Read `ToastNotifier.Setting`; when not `Enabled` show a note in the dashboard and rely on the in-app marker.
7. **Defaults.** Off until the user turns it on; one global switch and a per-session mute, both in the dashboard.
8. **Payload.** Project label (leaf folder name), source and neutral text only; no session title unless proven not to derive from a prompt; no prompt, transcript text, file content, token or path (see the privacy review, which also covers the lock screen).

This is a design, not an implementation. The change touches the installer, the tray, the launcher and one server endpoint. It is filed as #413, which depends on #412 (the ADR) and blocks #349 and #408.

**ADR-0016 must change first.** Read in the repository: ADR-0016 fixes the set of token-handing launchers (the Start menu launcher `start-session-insights.ps1` and the tray), says `Read-ApiToken`, `Test-InstalledServerListening` and `Get-LaunchUrl` are identical in both launchers with a test that asserts it, and says it will not copy the launcher script into source installs. This design breaks each of those:

- The protocol handler is a third launcher that reads the token and hands it to a browser.
- The tray poll makes the tray an API client that sends the token on a timer, which ADR-0016 does not cover.
- A launcher reachable through a registered scheme is invoked by anything that can open a link, including any web page, not only by the user's own shortcut.
- Source installs have no copy of the launcher, so the click path for them was open (no toast, a tray-only click handler, or a copied launcher that ADR-0016 forbids). The owner decided: no toast and no click path, only the in-app marker (#412).

So the implementation issue must start with a new ADR that supersedes ADR-0016 (a changed decision is a new superseding ADR; the old ADR changes only its status line, per the ADR rules; #412 chose this), and with a threat model for the protocol handler that any web page can invoke. The threat model must cover:

- what an allow-listed page argument can and cannot do;
- how the registered command line passes an externally influenced link to the launcher's argument parsing, which happens before any allow-list runs: how the link is quoted, that it reaches the launcher as one opaque value, that no launcher parameter can be set through it, and that it is validated before any other use;
- whether a page can use the handler to make the user's browser open the dashboard on demand or to probe whether Session Insights is installed;
- whether a confirmation is wanted.

Until that ADR is accepted, nothing here may be implemented.

## What #408 needs from the channel

#408 (read as data, not picked up) asks for a local Windows notification that links to the session when a session has been waiting for input longer than a threshold. From the channel it needs:

1. **A trigger from the server**, because the waiting state and its threshold live in the server (#256). The tray cannot know it without a signal.
2. **A payload limited to the project label (leaf folder name), the source and neutral text**, plus the incident id and the target session page. No session title (it may derive from prompt text) and no transcript content.
3. **A click that opens that session's page** (not only the dashboard home) with a valid token. This is why the protocol handler needs a page argument with an allow-listed `session/<id>` form, not only `machine`.
4. **One notification per incident**, with the incident id as the tag, removal of the toast when the session resumes or ends, and a "notified" state that survives a tray restart.
5. **Opt-in, a global off switch and a per-session mute.** These live in app settings, not in Windows; Windows only offers the per-app off switch the user already has.
6. **A fallback that does not depend on delivery**: the in-app marker, because Do Not Disturb and "notifications off" can hide a toast silently and the app cannot always tell.
7. **Latency up to the poll interval** (15 s today) is fine for a threshold of tens of seconds; a threshold below that is not served by option A as designed.

## Owner decisions

The seven decisions this investigation put to the owner were taken on 2026-12-11. They are recorded in #412 (the ADR that supersedes ADR-0016) and #413 (the implementation); this section only reflects what those issues state.

1. **Channel**: the tray shows the toast on a signal from the server. It polls one new authenticated loopback endpoint and shares the existing 15 s timer (option A). Option B was not chosen.
2. **Click path**: a per-user protocol handler registered by Setup. It reuses the ADR-0016 launcher logic, reads the token at click time, takes an allow-listed page name (including a `session/<id>` form for #408) and never puts the token in the toast.
3. **AUMID**: Setup adds it to the existing Start menu shortcut with Inno Setup `AppUserModelID` in `[Icons]`. #413 marks this as not verified and requires the implementation to verify it. Source installs get no toast and no click path, only the in-app marker.
4. **System snooze** in v1: not included. The app tracks the incident id and a per-session mute.
5. **Packages**: none. A notification library would still need the owner's approval.
6. **ADR-0016**: a new ADR supersedes it, written first and `Proposed` until accepted (#412). Nothing in #413 starts until it is accepted. The threat model requirements are in "ADR-0016 must change first".
7. **Scope**: filed as the implementation issue #413 (depends on #412), with #349 and #408 depending on it.

## Unknowns

- Whether the popup is visibly displayed for the probe AUMID (the agent could not see the screen), and with a Setup shortcut that carries an AUMID.
- Why `ToastNotifier.Setting` printed an empty value when the script ran directly from a shell, and `Enabled` when it ran from the Scheduled Task. Not investigated.
- Whether Windows displays a toast for an unregistered AUMID.
- Whether the click path works end to end: no click was performed. Protocol activation and the in-process `Activated` event are from Docs only.
- Whether Inno Setup can set an AUMID on a shortcut as expected (not verified here).
- Where on disk Windows stores toast content, and whether an expired toast is removed there too (the three-day default expiry is documented, see section 3); whether a snoozed toast can be removed by the app.
- Whether `ToastNotificationManagerForUser.NotificationMode` and `FocusSessionManager` (both documented from 10.0.23504.0, Insider Preview) are available on released Windows builds, and whether `NotificationMode` reports Do Not Disturb; untested for both. The Focus session state is a different thing.
- Whether `ToastNotification.ExpirationTime` removes the toast from the Action Center for an unpackaged desktop app, and which `GetHistory` overload and argument give a desktop app its own toasts (for #413).
- Whether the raw WinRT toast path needs a shortcut with an AUMID today, given that current Learn pages say the libraries do not (section 2).
- Whether rebuilding the "notified" set from toast history at tray start works, or the flag has to live on the server (section 4); not tried.
- Whether the Web project, with a Windows target framework, still builds in PR CI (`windows-2025`) and still publishes in release packaging (`ubuntu-24.04`, `win-x64` self-contained); not tried.
- Whether the server fails or falls back to another port when the configured port is busy.

## Next step

Per the owner's amendment of acceptance criterion 1, the checks below belong to the implementation issue that follows, not to this investigation. They need a person at the screen, on a machine with the Setup-installed app, and would close most unknowns above: add an AUMID to the shortcut, show one toast from the tray, see it on screen, click it, show a second toast with the same Tag, turn Do Not Disturb on and show it again, turn notifications for the app off and read `Setting`, and try `NotificationMode`. Before that issue starts, the ADR-0016 change above is the first step.
