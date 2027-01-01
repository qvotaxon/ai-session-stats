# ADR-0023 – Offer Claude Code deny rules as a dashboard opt-in that writes only fixed Edit rules into the user's own settings

## Status

Accepted (2026-12-12)

## Prologue (Summary)

In the context of Session Insights, whose installed copy has Claude Code run `claude-statusline.ps1` from the per-user install folder on every status line update, facing the fact that any process of the same user, including an AI coding agent in an automatic permission mode, can change that script or the `statusLine` setting that points at it, we decided for a drift check that warns on the dashboard, and for an opt-in on the Settings page that, after explicit confirmation, adds three fixed `Edit(...)` deny rules (the install's `app` and `tools` folders and the settings file itself) to `permissions.deny` of the user's own Claude Code user settings, and that uninstall removes again, to achieve a cheap extra bar against edits by Claude Code's own file tools without a per-machine install, accepting that Session Insights now writes into another tool's configuration, that the rules are not a security boundary for shell commands or scripts, and that the settings file is not backed up.

## Discussion (Context)

This ADR records what #436 implemented (PR #440). The owner made the decisions during that work and they are recorded in the PR #440 body, not in issue #436. The code is the evidence for every claim below that names a file. It follows the investigation `docs/investigations/claude-allowance-without-statusline.md` (#435), which found the status line to be the only documented, passive source of the Claude allowance, so the script stays.

Forces and constraints:

- Claude Code runs `claude-statusline.ps1` with the user's rights, outside its own permission rules. The script and the `statusLine` setting live in the user's own profile, so same-user compromise stays out of scope (`SECURITY.md`); this is defence in depth, not a vulnerability fix.
- This is the first time Session Insights writes into another tool's configuration, and the first time the backend reads Claude Code's `settings.json` at all (before #440 it read only transcripts and its own files). The file is the `settings.json` of the resolved Claude config folder (the `ClaudeConfigDir` option, else `CLAUDE_CONFIG_DIR`, else `.claude` in the user profile), which is the user's own by default. ADR-0017 (own data only) is met on that basis: nothing from the file is stored, logged or sent.
- The settings file can hold secrets (its `env` object), and Claude Code writes the file too.
- Setup is per user and needs no admin rights (ADR-0004). Uninstall leaves no traces (ADR-0004).
- Claude Code's permission documentation gives the Windows path form `//c/Users/x`; a `Write(path)` rule does not match, so the rules are `Edit(...)`. It applies a rule through a symbolic link or junction only on macOS and Linux, so on Windows a rule for a path under a link would not protect the real folder.
- Observed in a live check on a preview install on 2026-12-12 (not a test in this repository): the rules blocked Claude Code's Edit and Write tools in a running session without a restart; a path written in a different letter case was blocked too; the drift check flagged a changed `statusLine` and a changed script.

Non-goals: a security boundary against shell commands, scripts or any process other than Claude Code's file tools; protection against a user or administrator who edits the file by hand; managed settings (the README documents them for administrators, and a managed policy can pin the same keys above the user's file); anything that reads or changes another user's settings.

Options considered:

- **Install per machine in Program Files** (#432, PR #433). It lost and was dropped before this decision. The gain was too small for what it costs: it needs a code-signing certificate and a UAC prompt on every update, and the installer is not code-signed today (`SECURITY.md`).
- **Write the rules from Setup instead of the dashboard.** It lost: the owner chose the dashboard in the work on #436 (recorded in the PR #440 body). > TODO: confirm the owner's reason; none is recorded. Facts from the code that bear on it: the tray updater replaces the app folder without running Setup (`tray.ps1` runs `update-release.ps1`, which never runs `uninstall-task.ps1`; `remove-claude-protection.tests.ps1` asserts this), so rules written by Setup would not follow a later change of the rule set, and the Settings page can show the exact rules in a confirm dialog (#436 asks to show them before writing).
- **Restore the file byte for byte from a backup on removal.** It lost: the owner decided on semantic removal with no backup (PR #440 body). The reasons below are derived from the code comment in `ClaudeProtection.cs` ("the settings file is never copied (it can hold secrets in `env`)") and from the fact that Claude Code writes the file too, so a restore would also discard later edits. Removal is semantic instead (see below).
- **No opt-in, warn only.** It lost as the whole answer. The drift check only reports a change after it happened, while #436 asks for deny rules so that Claude Code's file tools cannot edit the folders or the settings file. The warning stays as the second part of the decision (parts 1 and 2 of #436).

## Solution (Decision)

What we will do:

1. **Opt-in on the Settings page, installed copies only.** The "Protect Claude Code settings" card shows the exact rules in a confirm dialog. Nothing is written without the click. A source run shows that the feature is for installed copies only (`InstallLayout.IsInstalled`).
2. **Only `permissions.deny`, only fixed rules.** `POST` and `DELETE /api/v1/claude/protection` take no body, path or rule. The server computes `Edit(//<drive>/<app>/**)`, `Edit(//<drive>/<tools>/**)` and `Edit(//<drive>/<settings file>)` from its own install layout and the resolved Claude config directory. Every other setting is kept.
3. **Strict read, safe write.** The file is parsed strictly: comments, trailing commas, duplicate keys, a non-object root, a `permissions` that is not an object and a `deny` that is not a list are refused, and nothing is written. The write goes to a temp file in the same folder and is swapped in, after a check that the file still has the content that was read; if it changed (Claude Code writes it too) nothing is replaced and the user is asked to try again. The temp file is deleted afterwards on a best-effort basis: a failure to delete it is swallowed, so a `.settings-*.tmp` file with a copy of the settings can be left in the same folder, with the same access rights as the settings file.
4. **No backup copy** of the settings file, because it can hold secrets (apart from the best-effort temp file above).
5. **Refusals.** The opt-in is refused, with the reason on screen, for a UNC path, a path without a drive letter, a path with one of the characters `[ ] * ? { } ! ( )` (a rule cannot express them safely), and for a folder or the settings file that is, or sits under, a junction or symbolic link.
6. **Removal is semantic.** Removal deletes only the exact rule strings, and prunes only an empty `deny` list and then an empty `permissions` object that remain. Removal from the dashboard is offered only when all three rules are present: a partial state refuses removal, because a rule the user wrote earlier looks the same as one added here, and the user is told to add the missing rules first or to edit the file by hand.
7. **Uninstall removes the rules by default.** `uninstall-task.ps1` runs `remove-claude-protection.ps1`, which runs `SessionInsights.Web.exe --remove-claude-protection` (`ClaudeProtectionCommand`) while the exe still exists, so that uninstall still leaves no traces (ADR-0004). Setup records the uninstall command at install time and the tray updater never refreshes it, so the default (no switch) must be the removing one. The tray's release updater (`update-release.ps1`) never runs `uninstall-task.ps1`, and the callers that do run it for a non-uninstall (Setup over an existing install, and `update.ps1` for a source checkout) pass `-KeepClaudeProtection`, so the rules stay (the owner's "inverted switch"). The one-shot mode of the exe (`ClaudeProtectionCommand`) removes whichever exact rules are present, also a partial set and also under a link (`refusePartial: false`), writes nothing on any failure, prints a path-free message and returns exit code 0 to 3. The PowerShell wrapper is what guards the call: `uninstall-task.ps1` runs the removal first, catches any failure and never stops the uninstall, and `remove-claude-protection.ps1` logs the outcome to `uninstall.log` in the data folder. That folder is deleted by Setup at the end of the uninstall (`usPostUninstall`, ADR-0004), so a failed removal leaves the rules behind with no lasting notice.
8. **Drift check, warning only.** The server stamps the SHA-256 of the shipped `claude-statusline.ps1` into the assembly at build time. At startup (status value only in the log) and whenever the dashboard asks, an installed copy compares the installed script with that hash and the `statusLine` of the user's own settings with the exact command from the README (`type` compared exactly to `command`; the command compared as a whole string without regard to letter case). The checker reports only the first failing check, so a changed script hides a `statusLine` problem until the script is restored. Home shows what differs: a changed or missing script, a missing or different `statusLine`, or unreadable settings. Only the `statusLine` key is read; nothing is stored or sent. A managed `statusLine` that the user's file does not repeat shows as "missing"; the README says this can be ignored.
9. **State in the dashboard and the README.** The UI and the README say the rules are not a security boundary for shell commands, and that the rule on the settings file also blocks Claude Code's own edits of that file (for example from `/statusline`).

What we will not do:

- Write anything other than the three rules, write without the confirmation, or take any path or rule from a request.
- Keep a copy of the settings file, or store, log or send anything from it.
- Remove anything other than the exact rule strings, or remove from a partial state through the dashboard. Removal cannot tell a rule the user wrote with the same text from one added here, so it takes out any entry with exactly those strings.
- Claim the rules stop shell commands, PowerShell scripts, other processes of the same user or an editor. Same-user compromise stays out of scope.
- Install per machine, or write the rules from Setup.

## Consequences (Results)

Positive:

- Claude Code's own file tools cannot edit the script, the install folders or the settings file, which was observed to hold in a running session without a restart, and also for a path in different letter case.
- The user sees the exact rules before they are written, and sees a warning when the script or the `statusLine` drifts.
- Uninstall removes only the exact rule strings from the user's Claude Code settings (formatting is normalised, see below), and updates do not take the rules away.

Negative:

- Session Insights now writes into another tool's configuration, so a bug here can damage the user's Claude Code settings. The strict parse, the changed-content check and "nothing written on any failure" are the mitigation; the atomic swap leaves a small window between the check and the swap that the file system does not let us close.
- The rules are not a boundary for shell commands or scripts, so the protection is partial by design.
- The rule on the settings file blocks Claude Code's own edits of it, for example `/statusline`; the user must remove the rules first.
- Without a backup, a removal cannot restore the exact bytes; formatting of the file is normalised on every write (indented, relaxed escaping).
- A failed removal at uninstall (the exe cannot start, the file is invalid JSON, it changed during the write) leaves the rules in the user's settings. The only record is `uninstall.log`, which Setup deletes with the data folder, so there is no lasting notice. The rules then point at folders that no longer exist and still block Claude Code's edits of the settings file.
- A failed delete of the temp file can leave a `.settings-*.tmp` copy of the settings next to the settings file (see Solution, point 3).
- Removal also takes out a rule the user wrote by hand with exactly the same text.
- The recorded uninstall command of an older Setup is covered because the `[UninstallRun]` line has not changed since #19: it runs `{app}\uninstall-task.ps1`, which the updater replaces, and `package-release.yml` ships `remove-claude-protection.ps1` next to it. > TODO: confirm by running an uninstall of an install made by a real older Setup, which was not done here.
- The feature is unavailable on macOS and Linux: the code refuses any path without a drive letter.

Follow-ups:

- The owner sets this ADR to Accepted by merging the #446 pull request.
- If Claude Code changes how it matches permission rules (path form, case or link handling), the rule format and the live check of 2026-12-12 must be repeated. Trigger: a Claude Code release that changes its permissions documentation. > TODO: confirm who watches this.
- Where a failed removal at uninstall is reported, since `uninstall.log` is deleted with the data folder. Tracked in #453.
- A per-machine install is reconsidered only if a code-signing certificate exists; that is a new ADR.

## Amendment 2026-12-12: report a failed rule removal at uninstall (#453)

- `remove-claude-protection.ps1` reports its outcome as one line, `ClaudeProtectionRemoval=ok` or `ClaudeProtectionRemoval=failed`, and still always exits 0.
- On any outcome other than ok, `uninstall-task.ps1` starts a separate hidden Windows PowerShell that the uninstall does not wait for. It shows a warning message box that names no path and no rule text, leaves no file, and tells the user to remove the three Edit rules (two for the app and tools folders, one for settings.json) with /permissions, or by hand.
- The notice lives in the app-folder scripts, so tray-updated installs whose uninstaller came from an older Setup get it too.
- The negative consequence "no lasting notice" and the #453 follow-up are therefore resolved.
- A silent uninstall still shows the box afterwards.
- A real uninstall with a failing removal was not run. > TODO: confirm

## Amendment 2026-12-20: the real uninstall with a failing removal was run (#530)

- This answers two TODO lines. The one in Consequences asks to confirm the recorded uninstall command of an older Setup by running an uninstall of an install made by a real older Setup. The one in the amendment of 2026-12-12 says that a real uninstall with a failing removal was not run. The spike ran the released Setups of v1.10.0 and v1.11.0 over an existing install and then uninstalled it, which answers both. The TODO lines themselves stay as written.
- The owner ran the real uninstall with the removal of the deny rules forced to fail, in interactive mode and silent mode (`/VERYSILENT /SUPPRESSMSGBOXES`), on a real per-user install. The facts in the next five lines were measured on that install.
- `uninstall-task.ps1` ran once per uninstall, in both modes.
- The warning appeared once in both modes, including with `/SUPPRESSMSGBOXES`.
- The uninstaller did not wait for the warning. It ended with a success message that does not mention the failed removal.
- The warning was visible with `runhidden`: it appeared on top of other windows, and in the interactive mode before the progress bar.
- The deny rules stayed in place when the removal failed.
- The order of the uninstall events was `usUninstall`, then the `[UninstallRun]` entries, then the file deletion, `usPostUninstall` and `usDone`. A detached child kept running 5 seconds after `usDone`. This order was measured with a separate throwaway Setup with its own AppId (NQ8), not on the real per-user install.

## Amendment 2026-12-31: The owner confirms why the dashboard writes the rules and not Setup (#599)

On 2026-12-20 the owner answered the TODO in the rejected option "Write the rules from Setup instead of the dashboard". The TODO line itself stays as written. The owner confirms the reasons that the record gives there from the code:

- The tray updater replaces the app folder without running Setup, so rules written by Setup would not follow a later change of the rule set.
- The Settings page can show the exact rules in a confirm dialog before it writes them.
