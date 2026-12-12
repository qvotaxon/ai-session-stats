# ADR-0023 – Offer Claude Code deny rules as a dashboard opt-in that writes only fixed Edit rules into the user's own settings

## Status

Proposed (2026-12-12). Becomes Accepted when the #446 pull request merges.

## Prologue (Summary)

In the context of Session Insights, whose installed copy has Claude Code run `claude-statusline.ps1` from the per-user install folder on every status line update, facing the fact that any process of the same user, including an AI coding agent in an automatic permission mode, can change that script or the `statusLine` setting that points at it, we decided for a drift check that warns on the dashboard, and for an opt-in on the Settings page that, after explicit confirmation, adds three fixed `Edit(...)` deny rules (the install's `app` and `tools` folders and the settings file itself) to `permissions.deny` of the user's own Claude Code user settings, and that uninstall removes again, to achieve a cheap extra bar against edits by Claude Code's own file tools without a per-machine install, accepting that Session Insights now writes into another tool's configuration, that the rules are not a security boundary for shell commands or scripts, and that the settings file is not backed up.

## Discussion (Context)

This ADR records what #436 implemented (PR #440) and the owner's decisions in that issue. The code is the evidence for every claim below that names a file. It follows the investigation `docs/investigations/claude-allowance-without-statusline.md` (#435), which found the status line to be the only documented source of the Claude allowance, so the script stays.

Forces and constraints:

- Claude Code runs `claude-statusline.ps1` with the user's rights, outside its own permission rules. The script and the `statusLine` setting live in the user's own profile, so same-user compromise stays out of scope (`SECURITY.md`); this is defence in depth, not a vulnerability fix.
- This is the first time Session Insights writes into another tool's configuration. Until now it read Claude Code transcripts and the settings file only to find the status line. ADR-0017 (own data only) is met: only the running user's own settings file is touched, and nothing from it is stored, logged or sent.
- The settings file can hold secrets (its `env` object), and Claude Code writes the file too.
- Setup is per user and needs no admin rights (ADR-0004). Uninstall leaves no traces (ADR-0004).
- Claude Code's permission documentation gives the Windows path form `//c/Users/x`; a `Write(path)` rule does not match, so the rules are `Edit(...)`. It applies a rule through a symbolic link or junction only on macOS and Linux, so on Windows a rule for a path under a link would not protect the real folder.
- Observed on 2026-12-12 on a preview install (a live check by the owner, not a test in this repository): the rules blocked Claude Code's Edit and Write tools in a running session without a restart; a path written in a different letter case was blocked too; the drift check flagged a changed `statusLine` and a changed script.

Non-goals: a security boundary against shell commands, scripts or any process other than Claude Code's file tools; protection against a user or administrator who edits the file by hand; managed settings (the README documents them for administrators, and a managed policy can pin the same keys above the user's file); anything that reads or changes another user's settings.

Options considered:

- **Install per machine in Program Files** (#432, PR #433). It lost and was dropped before this decision. The gain was too small for what it costs: it needs a code-signing certificate and a UAC prompt on every update, and the installer is not code-signed today (`SECURITY.md`).
- **Write the rules from Setup instead of the dashboard.** It lost. Setup would write into the settings file before the user has seen the exact rules, and the tray updates the app without running Setup, so a later change of the rule set would have no moment of consent. The Settings page can show the exact rules in a confirm dialog and can also show the current state.
- **Restore the file byte for byte from a backup on removal.** It lost. The file can hold secrets, and a copy would put them in a second place with the same access rights but no owner; Claude Code also keeps changing the file, so a restore would discard the user's later edits. Removal is semantic instead (see below).
- **No opt-in, warn only.** It lost as the whole answer: the drift check says that something changed, after the fact, and the owner wanted the option to prevent Claude Code's own file tools from making the change. The warning stays as the second part of the decision.
- **Write the rules for every install and leave them at uninstall.** It lost: it breaks "no traces" (ADR-0004) and writes without consent.

## Solution (Decision)

What we will do:

1. **Opt-in on the Settings page, installed copies only.** The "Protect Claude Code settings" card shows the exact rules in a confirm dialog. Nothing is written without the click. A source run shows that the feature is for installed copies only (`InstallLayout.IsInstalled`).
2. **Only `permissions.deny`, only fixed rules.** `POST` and `DELETE /api/v1/claude/protection` take no body, path or rule. The server computes `Edit(//<drive>/<app>/**)`, `Edit(//<drive>/<tools>/**)` and `Edit(//<drive>/<settings file>)` from its own install layout and the resolved Claude config directory. Every other setting is kept.
3. **Strict read, safe write.** The file is parsed strictly: comments, trailing commas, duplicate keys, a non-object root, a `permissions` that is not an object and a `deny` that is not a list are refused, and nothing is written. The write goes to a temp file in the same folder and is swapped in, after a check that the file still has the content that was read; if it changed (Claude Code writes it too) nothing is replaced and the user is asked to try again. The temp file is deleted afterwards.
4. **No backup copy** of the settings file, because it can hold secrets.
5. **Refusals.** The opt-in is refused, with the reason on screen, for a UNC path, a path without a drive letter, a path with one of the characters `[ ] * ? { } ! ( )` (a rule cannot express them safely), and for a folder or the settings file that is, or sits under, a junction or symbolic link.
6. **Removal is semantic.** Removal deletes only the exact rule strings, and prunes only an empty `deny` list and then an empty `permissions` object that remain. Removal from the dashboard is offered only when all three rules are present: a partial state refuses removal, because a rule the user wrote earlier looks the same as one added here, and the user is told to add the missing rules first or to edit the file by hand.
7. **Uninstall removes the rules by default.** `uninstall-task.ps1` runs `remove-claude-protection.ps1`, which runs `SessionInsights.Web.exe --remove-claude-protection` (`ClaudeProtectionCommand`) while the exe still exists, so that uninstall still leaves no traces (ADR-0004). Setup records the uninstall command at install time and the tray updater never refreshes it, so the default (no switch) must be the removing one. Updates and reinstalls over an existing install pass `-KeepClaudeProtection` and leave the rules alone (the owner's "inverted switch"). The one-shot mode removes whichever exact rules are present, also a partial set and also under a link, writes nothing on any failure, never stops the uninstall and logs a path-free outcome to `uninstall.log` in the data folder.
8. **Drift check, warning only.** The server stamps the SHA-256 of the shipped `claude-statusline.ps1` into the assembly at build time. At startup (status value only in the log) and whenever the dashboard asks, an installed copy compares the installed script with that hash and the `statusLine` of the user's own settings with the exact command from the README (type `command`, ignoring only letter case). Home shows what differs: a changed or missing script, a missing or different `statusLine`, or unreadable settings. Only the `statusLine` key is read; nothing is stored or sent. A managed `statusLine` that the user's file does not repeat shows as "missing"; the README says this can be ignored.
9. **State in the dashboard and the README.** The UI and the README say the rules are not a security boundary for shell commands, and that the rule on the settings file also blocks Claude Code's own edits of that file (for example from `/statusline`).

What we will not do:

- Write anything other than the three rules, write without the confirmation, or take any path or rule from a request.
- Keep a copy of the settings file, or store, log or send anything from it.
- Remove a rule that is not one of the exact strings, or remove from a partial state through the dashboard.
- Claim the rules stop shell commands, PowerShell scripts, other processes of the same user or an editor. Same-user compromise stays out of scope.
- Install per machine, or write the rules from Setup.

## Consequences (Results)

Positive:

- Claude Code's own file tools cannot edit the script, the install folders or the settings file, which was observed to hold in a running session without a restart, and also for a path in different letter case.
- The user sees the exact rules before they are written, and sees a warning when the script or the `statusLine` drifts.
- Uninstall leaves the user's Claude Code settings as they were, and updates do not take the rules away.

Negative:

- Session Insights now writes into another tool's configuration, so a bug here can damage the user's Claude Code settings. The strict parse, the changed-content check and "nothing written on any failure" are the mitigation; the atomic swap leaves a small window between the check and the swap that the file system does not let us close.
- The rules are not a boundary for shell commands or scripts, so the protection is partial by design.
- The rule on the settings file blocks Claude Code's own edits of it, for example `/statusline`; the user must remove the rules first.
- Without a backup, a removal cannot restore the exact bytes; formatting of the file is normalised on every write (indented, relaxed escaping).
- A user who removes the rules by hand from a partial state, or whose uninstaller cannot start the exe, keeps or loses rules without notice beyond the log line. > TODO: confirm that no earlier Setup records an uninstall command that is missing the removal behaviour; the code covers an older uninstaller entry through the default of `uninstall-task.ps1`, which was not tested against a real older Setup here.
- The behaviour on macOS and Linux was not verified (the installer is Windows only).

Follow-ups:

- The owner sets this ADR to Accepted by merging the #446 pull request.
- If Claude Code changes how it matches permission rules (path form, case or link handling), the rule format and the live check of 2026-12-12 must be repeated. Trigger: a Claude Code release that changes its permissions documentation. > TODO: confirm who watches this.
- A per-machine install is reconsidered only if a code-signing certificate exists; that is a new ADR.
