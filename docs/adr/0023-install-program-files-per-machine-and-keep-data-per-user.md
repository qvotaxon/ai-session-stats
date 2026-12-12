# ADR-0023 – Install the program files per machine, keep the data per user, and elevate each update

## Status

Proposed (2026-12-12). Would supersede [ADR-0004](0004-windows-installer.md) when accepted (#432).

## Prologue (Summary)

In the context of a per-user install (ADR-0004) whose server, tray, updater, verifier and Claude Code status line script all live in a folder that every process of the same user can write to, facing the wish to tighten the accepted threat model so that a process or AI agent running as that user cannot silently replace the code that Session Insights and Claude Code run, we decided for installing the program files and the verifier per machine in a folder that only administrators can write, keeping all data per user, and applying each update through one UAC-elevated, code-signed updater that runs only from that protected folder, to achieve program files whose integrity no longer depends on everything the user runs being trustworthy, accepting that the work waits for a code-signing certificate, a UAC prompt for Setup and every update, one program version shared by all users of the machine, and that a same-user process can still influence the non-elevated app at run time and change the commands that start it.

## Discussion (Context)

Background and constraints:

- ADR-0004 installs into `%LOCALAPPDATA%\SessionInsights\app` with `PrivilegesRequired=lowest`. ADR-0005 builds the tray updater on that folder: the tray copies the updater script to the system temporary directory and runs it as an on-demand scheduled task of the user (`scripts/tray.ps1`), which swaps the `app` folder and keeps its log, lock, download folder, backups and failed copies in the data folder next to it (`scripts/update-release.ps1`). ADR-0015 (which superseded ADR-0014) puts the pinned `gh` verifier and the Sigstore trusted root in `%LOCALAPPDATA%\SessionInsights\tools`, and retries a failed verification once with the live trusted root.
- The server and tray run as scheduled tasks of the user with `RunLevel Limited` (`scripts/install-task.ps1`, `scripts/install-tray.ps1`). The README tells users to point Claude Code's `statusLine` at `claude-statusline.ps1` in the app folder, run with `-ExecutionPolicy Bypass`. Claude Code starts it on every status line update, without a prompt and outside Claude Code's own permission rules.
- Same-user compromise beyond what the ADRs accept is out of scope in `SECURITY.md`, and ADR-0004 accepts a user-writable install. So this is not a vulnerability fix. It is a deliberate change to the threat model, as defence in depth.
- Since ADR-0004 the users of this tool run AI coding agents, often in an automatic permission mode. Such an agent runs as the user and can write to `%LOCALAPPDATA%`. A per-user install lets an agent that has been misled change code that later runs again and again outside its own session. This is the force that did not exist when ADR-0004 was written.
- ADR-0022 (after ADR-0016) checks that the process listening on the port is the installed server by comparing its executable path (`Test-InstalledServerListening` in `scripts/tray.ps1`), and relies on the install folder being writable only by its user. With a per-machine install every user's server runs from the same path, so on a machine with several signed-in users a path comparison alone no longer tells this user's server from another user's.

What a per-machine install protects, and what it does not:

- Protected: the files of the program folder and the verifier. A standard-user process can no longer replace the server, tray, updater, status line script or `gh` on disk.
- Not protected: the non-elevated processes at run time. The server, tray and status line script still run as the user, so a same-user process can still influence them through the user's environment, through the user's own data folder and through ordinary access to the user's own processes.
- Not protected: whatever points at the program files. The Claude Code `statusLine` value lives in the user's own `~/.claude/settings.json`. Whether a standard user can change the action of a scheduled task that an elevated Setup registered for them is not known. > TODO: confirm. ADR-0022's protocol registration is under HKCU, which the user can write.
- Not protected for a user who is an administrator: Microsoft does not treat UAC as a security boundary, so a same-user process of an administrator can reach elevated rights without the updater. > TODO: confirm the source. The gain is real for standard users and against an agent or tool that changes files but does not attack UAC.
- Claude Code documents a lever for the status line: managed settings (`C:\Program Files\ClaudeCode\managed-settings.json`, or the HKLM policy key) rank above user settings, so a managed `statusLine` should win over the user's own. With `allowManagedHooksOnly` Claude Code takes the `statusLine` only from managed settings, and it also blocks the user's own and plugins' hooks (Claude Code documentation: managed settings, hooks and status line pages, read 2026-12-12). The documentation does not state in so many words that a managed `statusLine` replaces a user `statusLine`. > TODO: confirm by a test on one machine.

Requirements and non-goals:

- Data stays per user: token, reports, `claude-allowance.json`, settings and the app's own logs stay in `%LOCALAPPDATA%\SessionInsights`. Nothing about which data is collected changes.
- GDPR (ADR-0017) is a hard requirement. A per-machine uninstall must still delete every user's data, tasks and registrations, as ADR-0004's uninstall does for one user today. A design that cannot do that is not shipped.
- No elevated step may run, read as code or write anything at a location a standard user can write.
- The UAC prompt for an update must name a verified publisher. An unsigned script prompts as `powershell.exe`, which a prompt from malware imitates exactly, and users would learn to approve it.
- Non-goal: protecting against an administrator, against a process that already runs elevated, or against an administrator's own same-user processes (see above).
- Non-goal: protecting the non-elevated app at run time, or the commands that start it.

Options considered:

- **Keep the per-user install (ADR-0004) and advise deny rules for AI agents.** Rejected as the only measure. Deny rules in an agent's settings stop that agent's file tools, but not a shell command, another tool or malware. Kept as advice in the README.
- **Per machine, with a SYSTEM service or a SYSTEM scheduled task that updates without a prompt.** Rejected. A process with SYSTEM rights that acts on a request or a file from the standard user is a classic local privilege escalation surface. That would trade a same-user integrity problem for a possible privilege escalation, which is worse.
- **Per machine with an unsigned PowerShell updater.** Rejected. It trains users to approve an anonymous `powershell.exe` prompt, and an elevated PowerShell process reads settings from the user's environment before its script can defend itself.
- **MSIX.** Its install folder is protected without admin rights, which would meet the goal. Rejected again, as in ADR-0004: its update model does not fit the provenance-verified zip update of ADR-0015. > TODO: confirm that this still holds once the project has a certificate, because MSIX's own blocker, the certificate, is then gone.
- **Per machine, elevate each update through a signed updater (chosen).**

## Solution (Decision)

Prerequisite:

- The project has a code-signing certificate before any of this is implemented. The elevated entry point of Setup and of the updater is a small signed executable, so the UAC prompt names a verified publisher. There is no issue for the certificate yet; #432 links it as a blocker once it exists.

What we will do:

- Setup becomes `PrivilegesRequired=admin` and installs the program files into `{commonpf64}\SessionInsights\app` and the verifier into `{commonpf64}\SessionInsights\tools`, with the default ACL of Program Files (administrators and SYSTEM may write, users may read and execute). The uninstaller goes per machine as well.
- Per-user steps of Setup (the scheduled tasks, the HKCU registrations of ADR-0022 and the data folder) run as the user who started Setup, not as the elevated account, which differs when a standard user enters an administrator's credentials. Inno Setup's `runasoriginaluser` flag does this for `[Run]` entries only when Setup elevated itself, not when it was started elevated, and is not allowed in `[UninstallRun]` (Inno Setup source, read 2026-12-12). > TODO: confirm how Setup handles a start that is already elevated.
- The tray no longer copies the updater to the temporary directory. When the user accepts an update, the tray starts the signed updater from the protected folder, passing only the tag it offered.
- The updater's working files move out of the user's data folder: the download and staging folder, the lock, the backups of the replaced app, the failed copy and the update log all live under the protected install root (for example `{commonpf64}\SessionInsights\update`). The log holds versions, machine paths and results, never a path in a user's profile or a user name, because every user of the machine can read it.
- The listener check of ADR-0022 also compares the owner of the listening process with the current user, and fails closed when the owner cannot be read. > TODO: confirm that the owner of another user's process can be read without elevation, or that it fails closed.
- Rules for every step that runs elevated (Setup's scripts, the updater and the uninstaller). An elevated step that reads, runs or writes a user-writable path lets a same-user process act as administrator, which is worse than the per-user install this ADR replaces. So:
  - It runs only code from the protected install root. Setup runs its scripts only after they have been copied there, never from a temporary folder.
  - It starts every program by full path from a system or protected folder, never through `PATH`, with a protected folder as its working directory.
  - It does not run with the environment it inherits, which the user can change. The signed entry point builds a fixed environment and starts every child process, PowerShell and `gh` included, with only that environment. `gh` gets a configuration and cache folder under the protected root.
  - It creates its staging folder itself, per run, and refuses one that already exists. It does not follow a junction or symbolic link anywhere it writes or deletes.
  - It writes nothing at a user-writable path.
  - It takes exactly one argument from the non-elevated tray, the tag, and checks it against the tag grammar. The tag selects a release; it never forms a path or a command. Provenance verification (ADR-0015) and the newer-release rule (ADR-0019) decide whether that release is applied. Whether the retry with the live trusted root stays in the elevated path is decided with the implementation. > TODO: confirm.
- With one shared program folder, an update while another signed-in user runs the app is refused with a message, and the updater does not stop other users' processes. > TODO: confirm with the owner.
- The uninstaller removes every user's Session Insights tasks and every user's data folder it can find on the machine. > TODO: confirm how it removes HKCU registrations of users who are not signed in; until that is solved the design does not ship (GDPR requirement above).
- `scripts/install.ps1` keeps the verified Setup file open without write sharing until Setup has started, so the file cannot be swapped between verification and the UAC prompt. > TODO: confirm that this works with a signed Setup.
- The README tells users to point Claude Code's `statusLine` at the script in the protected folder, and explains that a managed `statusLine` pins it against a same-user change.

What we will not do:

- Start implementation before the certificate exists.
- Add a SYSTEM service, a SYSTEM scheduled task or auto-elevation of updates.
- Update silently: every update shows a UAC prompt.
- Write Claude Code's managed settings from Setup. That is the user's or their administrator's choice.

Implementation notes:

- Migration: the first per-machine Setup on a machine with a per-user install stops and removes the per-user tasks and the per-user program folder, and keeps the per-user data folder. > TODO: confirm how a per-user install that only updates itself reaches this Setup, because its updater cannot elevate.
- Other users of the machine still need their own tasks and data folder. > TODO: confirm how a second user gets theirs.

## Consequences (Results)

Positive:

- A standard-user process, including an AI agent in automatic mode, can no longer replace the server, tray, updater, status line script or verifier on disk.
- The verifier can no longer be swapped before an update runs.
- The UAC prompt of an update names a verified publisher.

Negative:

- Nothing starts before the project has a code-signing certificate, which costs money and needs a yearly renewal and a safe place for the key.
- Setup and every update need an administrator and a UAC prompt. Users without admin rights cannot install or update on their own.
- More moving parts: a signed entry point, a protected staging folder, migration of existing installs, uninstall across user profiles.
- A same-user process can still influence the non-elevated app at run time and change the commands that start it. For an administrator user, UAC does not stop a same-user process at all.
- The listener check needs the owner of the listening process; if that cannot be read, the tray falls back to the token-free page more often.
- One version per machine for all its users, and an update waits until other users have closed the app.

Follow-ups, each with an owner or a trigger:

- An issue for getting a code-signing certificate, linked from #432 as a blocker. Owner: the owner.
- When this ADR is accepted, ADR-0004's status becomes `Superseded by ADR-0023` and the two link to each other. Whether ADR-0005 and ADR-0015 get an amendment or a superseding ADR for the parts that change (the temp copy of the updater, the working files, the location of the tools) is an owner decision. ADR-0022's listener check changes too. Owner: the owner. Trigger: acceptance.
- A test on one machine of a managed `statusLine`, with and without `allowManagedHooksOnly`. Owner: the owner. Trigger: before the README text is written.
- Implementation issues for Setup, the signed entry point, the updater, migration, uninstall and the README. Trigger: this ADR accepted and the certificate available.
- An implementation test checks the rules for elevated steps: no user-writable path is run, read as code or written, and no inherited environment reaches a child process. Trigger: the implementation pull request.
- `SECURITY.md`'s threat model and its description of the installer ("a per-user Windows installer") are updated with the implementation. Trigger: the implementation pull request.
