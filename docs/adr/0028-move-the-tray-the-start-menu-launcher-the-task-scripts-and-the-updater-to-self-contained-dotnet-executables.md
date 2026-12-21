# ADR-0028 – Move the tray, the Start Menu launcher, the task scripts and the updater to self-contained .NET executables

## Status

Proposed (2026-12-20). Supersedes, once accepted, the parts of ADR-0004, ADR-0022, ADR-0023, ADR-0024 and ADR-0025 listed in its Solution; the rest of those records stands.

## Prologue (Summary)

In the context of the Windows components that ship with Session Insights (the tray, the Start Menu launcher, the task install and uninstall scripts, the Claude Code protection removal, and the updater with its start route), which are Windows PowerShell scripts started with `-ExecutionPolicy Bypass`, while the protocol handler already moved to a .NET executable (ADR-0025), facing launcher rules that exist twice with only interim tests to keep them equal, slow cold starts on the entry points that start PowerShell, structural tests in place of typed ones, and the need to keep self-update working for every installed version, we decided for two self-contained, single-file, trimmed executables next to the existing one (an app executable with verbs for the Start Menu launcher, the tray and maintenance, and an updater) built from one shared library, a tray on the Win32 notification-area API with toasts through the Windows SDK projection, task registration through the in-box `schtasks.exe`, an updater that keeps running from a temporary copy and is switched on one release after it ships, and forwarding scripts kept permanently under the names that earlier Setups registered, while the Claude Code status line hook stays `claude-statusline.ps1`, started by `powershell.exe -File`, to achieve one language and one copy of each security-relevant rule, typed tests and faster starts without asking users to install a runtime, accepting more interop code, one approved package, one executable built on a Windows runner, more unsigned executables for antivirus and SmartScreen to see, a move staged over several releases, three forwarding scripts that never go away, and a status line hook that stays on Windows PowerShell.

## Discussion (Context)

What exists (at the time of writing):

- The release archive is built and attested on `ubuntu-24.04`. It contains:
  - the server, as a self-contained `win-x64` folder publish;
  - the protocol handler `SessionInsights.Open.exe` (self-contained, single file, trimmed, ADR-0025);
  - the frontend;
  - the PowerShell scripts.
- Setup (ADR-0004) runs `uninstall-task.ps1`, `install-task.ps1 -PublishedApp` and `install-tray.ps1`. It registers:
  - a Start Menu shortcut that runs `start-session-insights.ps1` through a hidden `powershell.exe -ExecutionPolicy Bypass`;
  - an uninstaller that runs `uninstall-task.ps1` and `tray.ps1 -ClearNotifications` from the app folder.

  Self-update never changes these registrations.
- Every released updater runs the new archive's `install-task.ps1` and `install-tray.ps1` after the swap, and again after a rollback, against the restored older app.
- The server starts the updater through `start-update.ps1` (ADR-0024); the tray has its own copy of that route.
- The updater runs from a copy in the temporary folder, swaps only the app folder and rolls back on failure (ADR-0005, kept by ADR-0024). The update that delivers a new updater is applied by the updater already installed (ADR-0019).
- Claude Code runs `claude-statusline.ps1` through a `statusLine` command (`powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<path>\claude-statusline.ps1"`) that each user pastes from the README. The server checks that command and the script's hash (ADR-0023). This record leaves it as it is.
- No ADR records why these components were written in PowerShell.

Forces:

- **One copy of each rule.** The listener check, the page grammar and the launch address exist in C# and in two PowerShell launchers. ADR-0025 bounds the drift only until this move. ADR-0024 keeps the "newer than installed" rule in C# and in PowerShell.
- **Start time.** A cold Windows PowerShell start with the modules the launchers use took seconds on the click path (ADR-0025). The Start Menu entry starts the same Windows PowerShell with the same modules. > TODO: confirm the Start Menu time by measurement before acceptance.
- **No runtime for users** (ADR-0005, kept by ADR-0024). The updater runs while the app folder is moved, so it cannot use the server's runtime.
- **Self-update must never break.** A broken updater can only be repaired by running Setup. Every released updater checks the archive against its own list of files.
- **Registrations outlive the app folder.** The shortcut and the uninstall commands are written by the Setup that installed the copy.
- **Packages.** No package without the owner's approval. The owner approved `Microsoft.Windows.SDK.NET.Ref` for toasts on 2026-12-19.
- **Trimming and build host.**
  - The SDK disables trimming for Windows Forms and WPF, and built-in COM is trim-incompatible (Microsoft Learn). ADR-0024 rejected Task Scheduler COM.
  - Microsoft Learn advises building Windows-targeted projects on Windows for release. A `net10.0` executable with platform calls builds on Linux (ADR-0025).
- **Privacy (ADR-0017).** Nothing about what is read, stored or sent changes.

Non-goals:

- Changing what the app reads, stores or sends, or the server's endpoints.
- **The status line hook.** It stays `claude-statusline.ps1`, run by `powershell.exe -File` (see the options considered and point 8).
- **Widening the launchers' listener check, and the tray's "running" state.** The listener-scope widening is recorded in ADR-0027 and lands separately, before the shared library is extracted (owner decision, 2026-12-19); the library takes the widened rule as it stands. The tray's "running" state follows a record of its own. Both change ADR-0025's scope.
- **The first-install bootstrap script.** It stays PowerShell: it is the only provenance check on a first install.
- **The developer's source-checkout update script.** It stays as it is.
- The CI scripts, and the user's choice of terminal.
- Signing the executables.

Options considered:

- **Keep PowerShell.** Lost: the rules stay in two languages and starts stay slow.
- **One executable with modes for every role.** Lost:
  - it would give the click executable a second mode, which ADR-0025 forbids;
  - the updater must be copied whole to the temporary folder.
- **One executable per script, or per role (more new executables).** Lost: more unsigned files and more size, while only the click executable and the updater need to stand alone.
- **Framework-dependent executables.** Lost:
  - users would need a .NET runtime;
  - the updater cannot use the app folder's runtime while it moves that folder.
- **Windows Forms or WPF for the tray.** Lost: neither can be trimmed, and WPF has no tray icon.
- **Hand-written WinRT interop for toasts.** Lost: the owner approved the SDK projection, which is less code.
- **Building every executable on Windows.** Lost: only the executable with the Windows target framework needs it; the archive, its attestation and its bill of materials stay in one Linux job.
- **Task Scheduler COM, or the ScheduledTasks module behind the executable.** Lost: COM was rejected in ADR-0024 and is trim-incompatible; the module keeps PowerShell on the install path.
- **An updater that replaces its own running file.** Lost: a new failure mode in the one component users cannot repair.
- **Requiring every user to run the new Setup.** Lost: most copies only self-update.
- **A support-floor version after which the forwarding scripts go.** Lost: the owner keeps them permanently.
- **For the status line hook:**
  - **Leave the hook in PowerShell.** Chosen (owner's decision on #537, which dropped the earlier plan of a status line executable). Reasons:
    - the hook only writes the allowance to a file, so a few seconds of delay do not matter;
    - an extra unsigned executable in the user's Claude Code settings raises more questions than it answers for people who look at what they run;
    - no single command line starts an executable in both Git Bash and PowerShell for every user folder (see the next option);
    - Smart App Control blocks an unsigned executable on a machine where it is on ("An Application Control policy has blocked this file"), which supports the second reason.
  - **A status line executable (`SessionInsights.StatusLine.exe`) started by a command form per path.** Lost. Claude Code runs the status line command through Git Bash when it is installed, and through PowerShell otherwise. Measured on a clean Windows 11 machine with Claude Code and the published single-file executable, with three command forms and the `&` form:
    - an unquoted path with forward slashes works in both shells, but only for a path without a space or apostrophe; a space splits the command, and an apostrophe is a syntax error;
    - a quoted path (backslashes or forward slashes) works in Git Bash for every path, but in PowerShell a quoted path alone is only a string, so nothing runs (exit code 0, the path is printed, no file written);
    - `& "path"` works in PowerShell for every path, but is a syntax error in Git Bash;
    - so no single command line starts the executable in both Git Bash and PowerShell for every user folder. Only the existing `powershell.exe` command does.
  - **A status line executable, with the server detecting the user's shell.** Lost. Analysis for this record, not measured: a wrong guess fails silently (the hook writes nothing and nothing says so), and the server would have to follow a choice Claude Code makes. > TODO: confirm that the owner weighed these reasons.
  - **A status line executable next to the script, keeping both.** Lost. Analysis for this record, not measured: two copies of the hook to keep equal and two commands to check, which is the duplication this record removes elsewhere. > TODO: confirm that the owner weighed this reason.
  - **The app writes the user's `statusLine`.** Lost: outside ADR-0023's limits.

## Solution (Decision)

What we will do:

1. **Executables.** Besides `SessionInsights.Open.exe` (unchanged role), the app ships two:
   - `SessionInsights.exe`, with verbs:
     - the Start Menu launcher (the default): starts the server and tray tasks, waits for the server as today, and opens the page under ADR-0025's rules;
     - the tray: menu, poll, toasts, update notice and the start of the updater;
     - maintenance: install and remove the tasks, remove the Claude Code protection rules, clear the notifications. Setup, its uninstaller and the updater use these.
   - `SessionInsights.Updater.exe`, with two verbs:
     - `start`: copies the updater to the temporary folder, then registers and starts the on-demand task;
     - `apply`: what that task runs.

   `SessionInsights.exe` refuses an unknown verb or option without any side effect, and reports the verbs it supports when asked. Every script that may run against an older app (after a rollback, from Setup's temporary folder, or from a source checkout) asks for the supported verbs and decides by them, never by the presence of a file.
2. **Build.** All are self-contained, single file and trimmed, for `win-x64`, built from one shared library.
   - `SessionInsights.Open.exe` and `SessionInsights.Updater.exe` target `net10.0` and are published on `ubuntu-24.04` in the packaging job.
   - `SessionInsights.exe` targets a Windows target framework and uses the Windows SDK projection (the owner approved the `Microsoft.Windows.SDK.NET.Ref` targeting pack on 2026-12-19). It is published on `windows-2025` in the same release workflow and handed to the packaging job as an artifact. The archive, its attestation and its bill of materials stay in the packaging job. > TODO: confirm the Windows SDK version in the target framework, and that the trimmed build keeps toasts working.
3. **Tray.** Built on the Win32 notification-area API (`Shell_NotifyIcon`, a message-only window and a popup menu) through platform calls. Toasts go through the projection with the AUMID `SessionInsights.Desktop`, and the toast XML is built through the XML DOM.
4. **Tasks.** Registered, started, ended and removed with `schtasks.exe` and Task Scheduler XML, with the same principal (`Interactive`, `Limited`), triggers and settings as today.
5. **Updater.** It keeps every rule of ADR-0015, ADR-0019 and ADR-0024:
   - provenance only through `tools\gh.exe`, with both pins;
   - the version checks;
   - the lock, and the tray stop and restore;
   - the swap of the app folder only, the health wait and rollback;
   - `app-failed-*` and `update.log`.

   It also:
   - stops every process running from the app folder before the swap;
   - runs from a copy in the temporary folder and never replaces its own running file;
   - ships in one release unused; the start routes switch to it only in a later release, after a release containing it exists;
   - after a swap or a rollback, registers the tasks through the maintenance verbs of the app then in place.

   The "newer than installed" rule is one shared implementation used by the server and the updater, with `scripts/tests/update-version-vectors.json` as its regression test.
6. **Forwarding scripts, kept permanently.** `start-session-insights.ps1`, `uninstall-task.ps1` and `tray.ps1` stay in the app folder for copies whose shortcut or uninstaller an earlier Setup registered.
   - Each starts the matching executable with the same arguments, waits for it and returns its exit code.
   - `tray.ps1` forwards only the notification clearing.
   - `uninstall-task.ps1` forwards to the executable in the install folder it is given, because Setup and the source-checkout script run it from elsewhere. When that executable cannot uninstall, the script takes a path that works for that app, without any script this move removes and without a dialog hosted by PowerShell. The step that makes it a forwarder decides that path.
   - A new Setup registers the executables directly.
7. **Older PowerShell updaters.** While an install may still be updated by a PowerShell updater, the archive keeps everything any released updater needs: the files its completeness check requires, and `install-task.ps1` and `install-tray.ps1` with the parameters and side effects it relies on. A test pins this, from a data file with one entry per released version (stable and preview). From the first release that ships it, the data file also holds the new updater's own list. Those two scripts register through the executables when the app in place reports the needed verb, and through the scripts otherwise. A verb query that fails or gives no usable answer never leads to a forwarding script being registered as the tray or the server. When the owner confirms that all known installs run a release whose update start uses the .NET updater, the PowerShell updater is removed, and the two scripts are removed from the release archive. They stay in the repository for the source-checkout update script.
8. **Status line hook: unchanged.**
   - The hook stays `claude-statusline.ps1`, run by `powershell.exe -File` from the command the user pastes. Windows PowerShell stays a requirement for it, even after the cleanup step of point 9.
   - Point 8 of ADR-0023 (the drift check of `claude-statusline.ps1`: its hash and the exact command) stays in force. This record does not supersede ADR-0023 for it.
   - The script is not removed with the PowerShell updater. The user's command does not change, and the dashboard shows no new instruction.
   - No status line executable is built, shipped or recognised. The reasons are under "For the status line hook" in the options considered.
9. **Order.** Each step ships alone, while PowerShell and .NET coexist:
   1. the shared library;
   2. the Start Menu launcher, with the Windows build job;
   3. the tray;
   4. the maintenance verbs;
   5. the updater, shipped unused;
   6. the updater, switched on;
   7. last, the removal of the PowerShell updater and what only it needed.

   The steps for the tray and for switching on the updater are each checked with a real self-update to the published stable release, including a forced rollback. The updater that ships unused is first run by hand on a test install before the step that switches it on. The first real run of the new updater is the update after that step, and that update is checked the same way.
10. **Tests.** Each executable has its own xUnit project. Pure rules are table tests, effects are tested through seams, and each executable has a test of the published file on Windows. Structural checks of the scripts are replaced by behavioural tests. A PowerShell test is removed only in the change that removes its script, or turns it into a forwarding script, and that change names, for each assertion, the property it protected and the test that now protects it.
11. **Security does not decrease.** The owner's principle: nothing in security may decrease in quality or coverage. Every security control a step touches gets an equal or stronger successor, named with the test that proves it, before the old control goes. The controls include:
    - build provenance, the bill of materials and provenance verification;
    - hash and version checks;
    - token handling;
    - the listener and image-path check;
    - the deny rules and their warning;
    - the update lock;
    - the `Limited` run level of the tasks.

    A step that cannot show this does not ship.
12. **Warning when the deny rules cannot be removed at uninstall.** This record sets the limits; the maintenance step decides the mechanism and records it in an amendment that its issue asks for. Whatever the mechanism:
    - no dialog is hosted by PowerShell;
    - an uninstall never hangs, and a silent uninstall stays unattended;
    - the warning reaches the user, with no path and no rule text, also for copies whose uninstaller an older Setup registered;
    - the removal runs once per uninstall, and the uninstall always continues and removes the app and its data folder;
    - nothing in security or privacy decreases.

What we will not do:

- Add any package besides the approved targeting pack, compile code at run time, or use Windows Forms, WPF or built-in COM in the new executables.
- Start PowerShell from the new executables. The one exception is interim: until the start routes switch to the new updater, the tray starts the update through the shipped `start-update.ps1`, as the server does.
- Show any dialog hosted by PowerShell.
- Let any security control get weaker, or cover less, than it does today.
- Change what the app reads, stores or sends.
- Remove a forwarding script; remove a file a PowerShell updater needs before the owner's confirmation.
- Let the updater replace its own running file.
- Write the user's Claude Code settings.

What this replaces, and nothing else:

- **ADR-0004:** Setup running `install-task.ps1 -PublishedApp`, `install-tray.ps1` and `uninstall-task.ps1`, and the uninstaller running `uninstall-task.ps1`. Replaced by points 1, 6 and 7.
- **ADR-0022:** Solution 1's "from PowerShell 5.1 through the Windows Runtime, with no package". Replaced by points 2 and 3. The channel, the endpoint and the rest of Solution 1 stand.
- **ADR-0024:**
  - the start through `start-update.ps1` and the tray's own copy of the start route, replaced by points 1 and 5;
  - the consequence that the "newer than installed" rule lives in two copies.
- **ADR-0025:** point 4 (two PowerShell launchers with five identical functions), and the follow-up on interim parity tests, which this ADR closes. ADR-0025's listener scope is not changed by this record; the separate change that widens it records that.
- **ADR-0023:**
  - point 7 (uninstall removes the rules through `uninstall-task.ps1` and `remove-claude-protection.ps1`), replaced by points 1, 6 and 12;
  - the amendment of 2026-12-12 (the warning shown by a separate Windows PowerShell), replaced by point 12.

  The rest of ADR-0023 stands, including the fixed rules, the strict read, the semantic removal and point 8 (the drift check of `claude-statusline.ps1`), which this record does not touch.

## Consequences (Results)

Positive:

- One language and one copy of the launcher rules, the listener check and the version rule.
- No `-ExecutionPolicy Bypass` and no hidden console on any entry point a new Setup registers. The status line hook is not one of them: it keeps `powershell.exe -NoProfile -ExecutionPolicy Bypass -File`, as it does today.
- Typed tests of behaviour instead of structural checks of script text.
- Faster starts of the Start Menu launcher and the tray (measured per step). The status line hook starts as it does today.
- No security control gets weaker or covers less. Several get stronger:
  - the tasks' run level is asserted on the generated task definition;
  - the bill of materials covers what single-file executables embed;
  - the entry points that move need no execution-policy bypass.

Negative:

- More interop code (notification area, menu, task XML), which reviewers must read in C#.
- One approved package, and one executable built on a Windows runner and handed to the Linux packaging job.
- More unsigned executables: each release's new files can be held or flagged by Defender or SmartScreen on first run.
- A larger archive and a larger temporary updater copy.
- The move takes several releases.
- Three forwarding scripts stay permanently. Copies set up by an older Setup run them, and so PowerShell, on their Start Menu entry and uninstaller.
- The status line hook stays on Windows PowerShell: Windows PowerShell stays a requirement for it, it keeps `-ExecutionPolicy Bypass` and its `-File` startup delay, and its drift check (ADR-0023, point 8) stays as it is.
- The updater that ships the new updater is the old one; the new updater runs from the release after.
- Every step carries a security mapping in its review: each control it touches, its successor and the test. That makes the steps slower to review.
- Three steps (the maintenance verbs and both updater steps) each need a release cut by hand, because their change alone makes no release. The owner types the release footer into the squash commit message at merge.

Follow-ups, each with an owner or a trigger:

- The status lines of ADR-0004, ADR-0023, ADR-0024 and ADR-0025 become `Superseded by ADR-0028 (<date>)`, limited to the parts listed above. ADR-0022 keeps `Superseded by ADR-0025 (2026-12-18).` and names ADR-0028, with its date, in the sentence after it. Both happen in the commit that sets this ADR to Accepted. Owner: the owner.
- The cleanup step. Trigger: the owner confirms that all known installs run a release whose update start uses the .NET updater.
- Measure the size and start time of each executable on the release build. Trigger: the step that adds it.
- The record for the tray's "running" state, and for the listener scope if the separate change has not recorded it. Trigger: the step for the tray's "running" state starts.
- The amendment that records the uninstall warning mechanism, within point 12. Trigger: the maintenance step's plan; its issue asks for the amendment.
- Signing the executables. Trigger: an antivirus or SmartScreen problem, or the owner's decision. Owner: the owner.
- The release pin file (`scripts/tests/fixtures/release-pin.json`). Trigger: every release that changes a file the pin names, or adds a released version, adds its entry to the pin file in the same pull request or release step. The owner of that step is S6 (#534), whose first checklist item already covers the release path. The pin test only checks the file against the current tree, and CI has no tags to compare it with, so this is a process follow-up, not a test.
