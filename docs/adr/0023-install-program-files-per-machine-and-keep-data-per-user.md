# ADR-0023 – Install the program files per machine, keep the data per user, and elevate each update

## Status

Proposed (2026-12-12). Would supersede [ADR-0004](0004-windows-installer.md) when accepted (#432).

## Prologue (Summary)

In the context of a per-user install (ADR-0004) whose server, tray, updater, verifier and Claude Code status line script all live in a folder that every process of the same user can write to, facing the wish to tighten the accepted threat model so that a process or AI agent running as that user cannot silently change the code that Session Insights and Claude Code run, we decided for installing the program files and the verifier per machine in a folder that only administrators can write, keeping all data per user, and applying each update through one UAC-elevated updater that runs only from that protected folder, to achieve program files whose integrity no longer depends on everything the user runs being trustworthy, accepting a UAC prompt for Setup and every update, a per-machine layout that every user of the machine shares, and that the commands which start the app (scheduled tasks, the Claude Code `statusLine` setting, per-user registrations) stay user-writable unless they are pinned elsewhere.

## Discussion (Context)

Background and constraints:

- ADR-0004 installs into `%LOCALAPPDATA%\SessionInsights\app` with `PrivilegesRequired=lowest`. ADR-0005 builds the tray updater on that folder: the tray copies the updater script to the system temporary directory and runs it as an on-demand scheduled task of the user (`scripts/tray.ps1`), which swaps the `app` folder. ADR-0014 and ADR-0015 put the pinned `gh` verifier and the Sigstore trusted root in `%LOCALAPPDATA%\SessionInsights\tools`.
- The server and tray run as scheduled tasks of the user with `RunLevel Limited` (`scripts/install-task.ps1`, `scripts/install-tray.ps1`). The README tells users to point Claude Code's `statusLine` at `claude-statusline.ps1` in the app folder, run with `-ExecutionPolicy Bypass`. Claude Code starts it on every status line update, without a prompt and outside Claude Code's own permission rules.
- Same-user compromise beyond what the ADRs accept is out of scope in `SECURITY.md`, and ADR-0004 accepts a user-writable install. So this is not a vulnerability fix. It is a deliberate change to the threat model, as defence in depth.
- Since ADR-0004 the users of this tool run AI coding agents, often in an automatic permission mode. Such an agent runs as the user and can write to `%LOCALAPPDATA%`. A per-user install lets an agent that has been misled change code that later runs again and again outside its own session. This is the force that did not exist when ADR-0004 was written.
- ADR-0022 (the protocol handler, after ADR-0016) relies on the install folder being writable only by its user for the check that the listening process is the installed server. A folder writable only by administrators meets that requirement as well or better.

What a per-machine install protects, and what it does not:

- Protected: the contents of the program folder and the verifier. A standard-user process can no longer replace the server, tray, updater, status line script or `gh`.
- Not protected by this ADR alone: whatever points at those files. The Claude Code `statusLine` value lives in the user's own `~/.claude/settings.json`, so a same-user process can point it at another script. The scheduled tasks are registered for the user. Whether a standard user can change the action of a task that an elevated Setup registered for them is not known. > TODO: confirm. ADR-0022's protocol registration is under HKCU, which the user can write.
- Claude Code documents a lever for the status line: managed settings (`C:\Program Files\ClaudeCode\managed-settings.json`, or the HKLM policy key) rank above user settings, and with `allowManagedHooksOnly` Claude Code takes the `statusLine` only from managed settings (Claude Code documentation: managed settings, hooks and status line pages, read 2026-12-12). The documentation does not state in so many words that a managed `statusLine` replaces a user `statusLine`; it follows from the general rule that managed settings win. > TODO: confirm by a test on one machine. Setting `allowManagedHooksOnly` also blocks the user's own and plugins' hooks, so it is a choice for the user or their administrator, not for Setup.

Requirements and non-goals:

- Data stays per user: token, reports, `claude-allowance.json`, logs, settings and backups stay in `%LOCALAPPDATA%\SessionInsights`. Nothing about which data is collected changes, so ADR-0017 is not affected beyond keeping each user's data in their own profile.
- No elevated component may run anything from a location a standard user can write: not a script, not the verifier, not a downloaded archive before it is verified and staged in a protected folder.
- Non-goal: protecting against an administrator or against a process that already runs elevated.
- Non-goal: protecting against a same-user process that changes where the app is started from (see above). This ADR only makes the program files tamper-resistant.

Options considered:

- **Keep the per-user install (ADR-0004) and advise deny rules for AI agents.** Rejected as the only measure. Deny rules in an agent's settings stop that agent's file tools, but not a shell command, another tool or malware. Kept as advice in the README.
- **Per machine, with a SYSTEM service or a SYSTEM scheduled task that updates without a prompt.** Rejected. A process with SYSTEM rights that acts on a request or a file from the standard user is a classic local privilege escalation surface. That would trade a same-user integrity problem for a possible privilege escalation, which is worse.
- **MSIX.** Its install folder is protected without admin rights, which would meet the goal. Rejected again, as in ADR-0004. A package needs a code-signing certificate that the project does not have, and its update model does not fit the provenance-verified zip update of ADR-0015. > TODO: confirm that the update-model point still holds.
- **Per-machine install, elevate each update (chosen).** Setup and the updater run elevated. The updater runs only from the protected folder, uses only the protected verifier, and verifies before it extracts. The cost is a UAC prompt for every update.

## Solution (Decision)

What we will do:

- Setup becomes `PrivilegesRequired=admin` and installs the program files into `{commonpf64}\SessionInsights\app`, and the verifier into `{commonpf64}\SessionInsights\tools`, with the default ACL of Program Files (administrators and SYSTEM may write, users may read and execute). The uninstaller goes per machine as well.
- Data stays in `%LOCALAPPDATA%\SessionInsights` for each user. The server and tray keep running as non-elevated scheduled tasks of each user who uses the app.
- The tray no longer copies the updater to the temporary directory. When the user accepts an update, the tray starts the updater from the protected folder with `Start-Process -Verb RunAs`, passing only the tag it offered, which the updater validates against its own grammar. Before the updater replaces the folder it runs from, it copies itself to a folder that only administrators can write. > TODO: confirm the folder, for example a per-run folder under the protected install root.
- The elevated updater downloads into that protected folder, verifies with the protected `gh` and trusted root exactly as ADR-0015 and ADR-0019 require, and only then extracts and swaps.
- Rules for every step that runs elevated (Setup's own scripts and the updater). An elevated process that reads, runs or writes a user-writable path lets a same-user process act as administrator, which is worse than the per-user install this ADR replaces. So:
  - It runs only code from the protected install root: no script in the temporary directory, no verifier in `%LOCALAPPDATA%`, no archive content before it has been verified and staged in the protected folder.
  - It starts `powershell.exe` and `gh.exe` by full path (the system `powershell.exe` under `%SystemRoot%`, `gh.exe` under the protected `tools`), never through `PATH`, and with the protected folder as its working directory.
  - It does not trust the environment it inherits. An elevated process of the same user gets that user's environment, which the user can change. The updater sets `PSModulePath`, `TEMP` and `TMP` to fixed system and protected values before it does anything else, turns off module autoloading, and imports only modules from the system folder. It runs with `-NoProfile`.
  - It creates its staging folder itself, per run, under the protected install root, and refuses to use one that already exists. It does not follow a junction or symbolic link anywhere it writes or deletes.
  - It writes nothing to a user-writable path. The update log moves to the protected install root; the tray, which runs as the user, reads it from there. This replaces ADR-0005's `update.log` outside the app folder in the user's data folder.
  - It takes exactly one argument from the non-elevated tray, the tag, and checks it against the tag grammar. The tag selects a release; it never forms a path or a command. Provenance verification and the newer-release rule (ADR-0019) decide whether that release is applied.
- The same rules apply to the uninstaller, which runs elevated as well.
- The README tells users to point Claude Code's `statusLine` at the script in the protected folder. It also explains that only managed settings with `allowManagedHooksOnly` pin that setting against a same-user change, and what that setting also blocks.

What we will not do:

- No SYSTEM service, no SYSTEM scheduled task and no auto-elevation of updates.
- No silent elevated updates: every update shows a UAC prompt.
- Setup does not write Claude Code's managed settings. That is the user's or their administrator's choice.

Implementation notes:

- Migration: the first per-machine Setup on a machine with a per-user install stops and removes the per-user tasks and the per-user program folder, and keeps the per-user data folder. > TODO: confirm how a per-user install that only updates itself reaches this Setup, because its updater cannot elevate.
- Several users on one machine share one program version. Each user still needs their own tasks and data. > TODO: confirm whether Setup registers tasks only for the installing user, and how another user gets theirs.
- ADR-0022's per-user protocol registration and the AUMID shortcut move to per-machine keys or stay per user. > TODO: confirm with #413.

## Consequences (Results)

Positive:

- A standard-user process, including an AI agent in automatic mode, can no longer replace the server, tray, updater, status line script or verifier.
- The installed-server check of ADR-0022 rests on a folder only administrators can write, which is stronger than a folder only the user can write.
- The verifier can no longer be swapped before an update runs.

Negative:

- Setup and every update need an administrator and a UAC prompt. Users without admin rights cannot install or update on their own.
- More moving parts in the updater: elevation, a protected staging folder, a copy of itself, migration of existing installs.
- The commands that start the app stay user-writable. The protection of the status line is complete only with managed settings, which is outside the app.
- One version per machine for all its users.
- Users get used to a UAC prompt for `powershell.exe`, because the updater is an unsigned script. A prompt from malware for `powershell.exe` looks the same. Signing a small updater executable would let the prompt name a verified publisher. Owner: the owner. Trigger: when the project gets a code-signing certificate.
- When a user without admin rights enters an administrator's credentials in the UAC prompt, the elevated updater runs as that administrator, so `%LOCALAPPDATA%` points at the administrator's profile. The rules above already keep the updater out of every user's data folder; any step that does need the user's folder must take it from the protected install, not from the environment. > TODO: confirm that no step needs it.
- An implementation test checks the rules for elevated steps: no user-writable path is run, read as code or written, and the inherited `PSModulePath`, `TEMP` and `PATH` are ignored. Trigger: the implementation pull request.

Follow-ups, each with an owner or a trigger:

- When this ADR is accepted, ADR-0004's status becomes `Superseded by ADR-0023` and the two link to each other. Whether ADR-0005, ADR-0014 and ADR-0015 get an amendment or a superseding ADR for the parts that change (the temp copy of the updater, the location of the tools) is an owner decision. Owner: the owner. Trigger: acceptance.
- A test on one machine of a managed `statusLine` with and without `allowManagedHooksOnly`. Owner: the owner. Trigger: before the README text is written.
- Implementation issues for Setup, the updater, migration and the README. Trigger: this ADR accepted.
- `SECURITY.md`'s threat model and the description of the installer in it ("a per-user Windows installer") are updated with the implementation. Trigger: the implementation pull request.
