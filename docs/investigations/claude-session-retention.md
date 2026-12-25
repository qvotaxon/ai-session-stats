# Claude Code session retention: warning the user before sessions are deleted

Investigation for [#726](https://github.com/qvotaxon/ai-session-stats/issues/726), 2026-12-25. No product code changed.

Claude Code deletes session transcripts after `cleanupPeriodDays` (30 days by default) without a message. This document says what that behaviour is, what Session Insights can and cannot know about it, and what the app should show.

## Recommendation

1. Show a card "Claude Code session retention" on Settings, and one dismissible `info` banner on Home while Claude Code's user settings set no value.
2. Let the user **copy** the setting and **open** `settings.json`. The app does not write the value. Writing it can be reconsidered later; it needs a new ADR.
3. Never state which value "applies", and never state that sessions are safe. State what the user settings file says, and that other sources can differ.
4. Stop the app's own report runs from deleting transcripts (they start Claude Code, so they can start the deletion). See follow-up 4.

## How the facts were checked

- **Docs:** the Claude Code pages listed under [Sources](#sources), fetched on 2026-12-25.
- **Tests:** Claude Code 2.1.358 on Windows, with a throwaway `CLAUDE_CONFIG_DIR`, a throwaway home, temp and project folder, a made-up API key and an unreachable API address, and made-up transcripts whose file times were set in the past. No real settings file or transcript was read or changed. Each scenario ran `claude -p` with made-up input and then checked which files still existed.
- Everything marked **unverified** was neither tested nor found in the docs.

## How Claude Code deletes sessions

| Fact | Status |
| --- | --- |
| `cleanupPeriodDays` is a whole number of days, minimum 1, default 30. No maximum is stated; the docs suggest `3650` for long retention. | Docs |
| `0` is a validation error. It does not mean "keep for ever" or "keep nothing". While it is in the file, the deletion is paused. (Before 2.1.89 it silently stopped transcripts from being written.) | Docs, changelog; pause tested |
| Precedence, highest first: managed settings, `--settings` on the command line, project `.claude/settings.local.json`, project `.claude/settings.json`, user `settings.json`. | Docs; project over user, local over project, and command line over user tested. Managed not tested |
| **The value of the folder a session starts in is used for all projects.** With `3650` in the user settings and `7` in one project's settings, a session started in that project deleted a 10-day-old transcript of another project. | Tested |
| The deletion is a background job that runs after a session starts, at most once per session. In the tests it started within seconds. If any session ran it in the last 24 hours, the next run is delayed by at least 10 minutes. | Docs; only the first part observed |
| `claude -p` runs it too, also with the flags the app's report run uses (`--no-session-persistence`, `--tools ""`, `--strict-mcp-config`, hooks disabled). `--bare` does not. | `-p` and the report flags tested (without `--resume`); `--bare` from docs |
| Age is the file's modification time, not the dates inside the transcript. | Tested |
| A settings file that is not valid JSON, or a retention key with an invalid value, pauses the deletion; `/status` shows a warning. A missing file means the default of 30. | Docs; tested |
| Deleted: transcripts with their subagent and tool result files, plan files, paste cache, usage reports, debug logs, task lists, backups and more. | Docs; transcript, subagent, tool result, plan, paste cache and usage report tested |
| Kept: auto memory files, `CLAUDE.md`, `history.jsonl` (unless the HIPAA configuration applies). | Docs; tested |
| Transcripts of sessions started or last continued in Claude Desktop or Cowork are kept at any age (since 2.1.248), unless `desktopSessionCleanupPeriodDays` is set, managed settings set `cleanupPeriodDays`, or the HIPAA configuration applies. | Docs; exemption for a transcript marked as Claude Desktop tested |
| Deleted transcripts are not shown again in `/resume`. No recovery is offered. | Docs |

Known reports against this behaviour: [anthropics/claude-code#41458](https://github.com/anthropics/claude-code/issues/41458) (open) reports deletions despite `99999`; [#62272](https://github.com/anthropics/claude-code/issues/62272), named in #726, was closed as its duplicate. Their cause is **unverified** here. The changelog also lists fixed cases where cleanup deleted more than the setting allowed (very large values, fixed in 2.1.310; `--setting-sources` without `user`, fixed in 2.1.101).

## The questions

### 1. Can the app reliably tell which value applies?

**No.** There is no single value: each session computes its own from its sources, and the sweep then covers all projects.

| Source | Can the app read it? |
| --- | --- |
| User `settings.json` | Yes. The app already reads this file for the status line check. It resolves the folder from its own `CLAUDE_CONFIG_DIR`, which can differ from that of a shell the user starts Claude Code in. |
| Managed file (`C:\Program Files\ClaudeCode\managed-settings.json`, `managed-settings.d\`) and registry policy | Yes, locally. Parsing them means following Claude Code's merge rules, which change. |
| Server-managed settings | Not reliably. Claude Code caches them in the config folder; the cache format is not a documented interface. |
| Project and local settings | Only for folders the app knows from transcripts. A new or moved project is unknown. |
| `--settings` of another start, or a mod that changes settings when read | No. |

So the app reports **what the user settings file says**, adds that managed settings can override it when a managed source exists (presence only), and says that a project or command-line setting can differ. A later step can warn about known project folders with a shorter value (follow-up 3).

### 2. When does the banner show, and how is it dismissed for good?

Show it on Home when all of these hold:

- the app has at least one Claude session;
- the user settings file is readable and does not set `cleanupPeriodDays` (or does not exist);
- no managed source was found;
- the user has not dismissed it.

The app does not know whether a session was last used in Claude Desktop (it reads that field only to recognise SDK runs and does not keep it), so this is no condition. A user with only Desktop sessions also sees the banner; its body says those are kept longer by default.

Any value the user set, short or long, ends the banner: it is their choice, and the app does not judge it. "Don't show again" hides it for good, stored in the browser's local storage (it returns in another browser or profile, which is acceptable). The Settings card stays.

Not proposed: a countdown such as "3 sessions will be deleted tomorrow". The deletion can run within seconds of the next session start, the app cannot know the value that start will use, and it would nag daily.

This needs two deviations from the design system, both needing the owner's agreement and a change in `docs/design-system/`: a dismissible banner (today a banner disappears only when its state clears), and two actions where "at most one action" is the rule.

### 3. Settings, "This machine", or both?

**Settings now.** "This machine" (#371) does not exist yet and is about disk use. When it lands it can link to the Settings card; the card should not be duplicated.

### 4. What is copied, and how is the file opened safely?

The server reads the file and returns which case applies, so the copied text is always right for it:

| Case | What is copied | Instruction |
| --- | --- | --- |
| No file, empty file, or `{}` | `{ "cleanupPeriodDays": 90 }` (the chosen number) | Replace the whole content, or create the file with this content. |
| Object with other settings, key absent | `"cleanupPeriodDays": 90,` (the chosen number, with the comma) | Paste it on a new line directly after the first `{`. |
| Key present, a whole number lower than the chosen one | The chosen number | Replace the number after `"cleanupPeriodDays"`. Do not add a second line. |
| Key present, a whole number equal to or higher than the chosen one | Nothing | Nothing to do. |
| Key present, not a valid value | Nothing | Set it to a whole number of at least 1. The app cannot tell which period was meant, so it suggests none. |
| Not valid JSON | Nothing | Fix the file first. Claude Code pauses the deletion while it cannot read it. |

**The app never leads the user to a shorter period.** A shorter value in the settings file makes Claude Code delete older sessions, from the next session start. So the app offers to copy only a period longer than the one set, and says what a shorter one does.

One snippet cannot be valid in every case, which is why the case is detected. The line with a trailing comma is valid only when another setting follows it, which the second row guarantees.

Opening:

- A `POST` endpoint with no body and no path: the server computes the path, as `POST /api/v1/claude/protection` does (ADR-0023).
- Start `notepad.exe` from the Windows system folder with the path as its only argument. Do not use the file association of `.json`: it can be set to a program that runs files.
- Refuse a network path and a file that is, or sits under, a junction or symbolic link, as ADR-0023 does.
- If the file does not exist, do not create it. Open its folder instead and show the whole content to copy. If the folder does not exist either, say so.

How Windows 11 Notepad behaves when started on a missing file or from a background process (window in front or not) is **unverified** and must be checked in the implementation.

### 5. Copy and open, or should the app write the value?

| | Copy and open | App writes after confirmation |
| --- | --- | --- |
| Steps for the user | Four to five: copy, open, paste, save | Two: choose, confirm |
| Main risk | A wrong paste makes the file invalid. Claude Code then pauses deletion, but a user who continues "without the broken settings" also runs without their hooks, status line and deny rules until it is fixed. | A bug damages another tool's configuration. A concurrent write by Claude Code must be detected. |
| Existing code | Small reader, one process start | The safe writer of ADR-0023 (strict parse, changed-content check, atomic swap) can be shared, but needs refactoring |
| Decisions needed | None | A new ADR: ADR-0023 rules out writing anything but its three rules. Also what uninstall does: removing the value would make the next session delete everything older than 30 days, so it must **not** be removed. |
| Effort (estimate) | S to M | M to L |

**Choose copy and open.** It gives most of the value without the app changing Claude Code's configuration. Reconsider writing if users report failed edits.

### 6. Which periods, and how is the downside explained?

Offer **90 days**, **1 year** (365) and **10 years** (3650), but only those longer than the value set, with the shortest of them preselected. With no value set that is 90; with 3650 or more there is no choice and no copy button. Say that a larger whole number works too, and that a shorter one deletes older sessions. 90 comes first because longer storage of possibly sensitive text should be a deliberate step (storage limitation). The downsides to state: more disk use, and prompts, code, command output and possibly secrets or personal data stay longer in plain text. Deleted sessions do not come back. The app has no figure for the disk growth and should not invent one.

### 7. How do we avoid promising that sessions are safe?

Describe the setting, not the outcome: "tells Claude Code how long to keep", never "your sessions are kept". Always include "This is not a backup". Do not show a green "protected" state. Do not name the upstream bug reports in the app; they age, and the backup sentence covers them.

### 8. Sessions from Claude Desktop and Cowork

Tell them: by default Claude Code keeps sessions started or last continued in Claude Desktop or Cowork past the period; this can differ on a managed computer. Do not suggest `desktopSessionCleanupPeriodDays`: its only effect is to delete more. Whether continuing such a session in a terminal ends the exemption follows from "last continued", but was not tested. Where Cowork stores its own data, and whether the app sees it, is **unverified**.

### 9. Does Copilot CLI have a comparable setting?

**None found; that it never deletes sessions could not be determined.** The configuration directory reference and the session pages document no retention setting for sessions. Deletion is manual: `/session delete`, `/session delete-all` and `/session prune --older-than DAYS`; `/session cleanup` only shows a summary. The Copilot CLI changelog mentions automatic removal of old logs and program versions, not sessions. Copilot CLI was not installed in the test environment, so nothing was tested. Synced sessions on GitHub follow their own retention. The app should say nothing about Copilot retention.

## Proposed UI texts

Numbers in braces come from the settings file.

**Home banner** (`info`)

- Title: "Claude Code's user settings set no retention period"
- Body: "Claude Code uses 30 days unless another setting says otherwise. It keeps sessions from Claude Desktop or Cowork longer by default."
- Actions: "Change retention period" (opens the Settings card), "Don't show again"

**Settings card**

- Title: "Claude Code session retention"
- Description: "Claude Code deletes session transcripts older than this period, without a message. Session Insights reads this value from Claude Code's user settings and does not change it."

| State | Text |
| --- | --- |
| Not set | "User settings: not set. Claude Code's default is 30 days." |
| Set | "User settings: {days} days." |
| Managed source present | "This computer has managed Claude Code settings. They can override the user settings." |
| Invalid value | "User settings: the retention value is not valid. Claude Code pauses the deletion until it is fixed." |
| Unreadable | "Claude Code's user settings file could not be read (it may be locked or not valid JSON)." |

- Always shown: "A project or command-line setting can differ, and a shorter one also applies to sessions of other projects."
- Always shown: "This is not a backup. Copy sessions that must not be lost."
- Choice "Retention period": "90 days", "1 year", "10 years" (only those longer than the value set)
- Always shown: "A shorter period deletes older sessions. From the next session start, Claude Code deletes transcripts older than the new value."
- Note: "A longer period uses more disk space and keeps prompts, code and command output longer in plain text, possibly including secrets or personal data. Deleted sessions do not come back."
- Desktop note: "By default Claude Code keeps sessions started or last continued in Claude Desktop or Cowork past this period."
- Buttons: "Copy setting", "Open settings.json" (or "Open settings folder" when the file does not exist)
- No copy button when the value set is at least the longest choice, or is not valid. Text for an invalid value: "Set the retention value to a whole number of at least 1. A shorter period than you meant deletes older sessions."
- Instructions, per case: the third column of the table under question 4, then "Save the file. The new period counts for sessions started after that."
- Copy failed: "Could not copy. The browser refused access to the clipboard. Select the text and copy it."
- Open failed: "Could not open the file. Open settings.json in Claude Code's configuration folder yourself."

That a session already running keeps the old value is **unverified**, so the text promises only new sessions.

## The app's own report runs

A Claude report run starts `claude -p --resume` in the working folder of the reported session, so that folder's project settings apply, and the run can start the deletion for all projects. This is Claude Code's normal behaviour on any start, but here the user asked for a report, not for a cleanup. The report run already passes `--settings`; adding a long `cleanupPeriodDays` there would keep the run from deleting anything, because the command line is above project and user settings (managed settings still win). Other sessions keep deleting as the user set. To verify before building: the run with `--resume`, and `--settings` over a project file.

## Smallest useful version, for release 1.13.0

The owner decided on 2026-12-25 that this does not go into 1.12.0 and that the banner is for 1.13.0. This section estimates effort and risk.

**Content:** the Home banner, a Settings card with one fixed suggestion (90 days, no choice list), copy per case, open the file or folder. The copy button shows only when no value is set or the value is below 90, so the suggestion can never shorten a period; the warning about a shorter period is always shown.

**Files and areas:**

- Backend: a DTO and interface in `Application/Common`, a reader and opener in `Infrastructure/Claude`, one controller (`GET`, and `POST` to open), registration.
- Frontend: a `features/claude-retention` folder (data hook, banner, card), one line each in the Home and Settings pages.
- Docs: `docs/design-system/patterns.md` and `components.md` (the banner deviation), README.

**Size:** about 6 new files and 6 changed files, 500 to 800 lines including tests. About 1 to 2 hours of agent time to build and pass the gates, plus review rounds and screenshots.

**Tests:** reader cases (no file, empty, `{}`, other keys, key present below, at and above 90, invalid value, invalid JSON, managed source present); no copy button at 90 or higher or on an invalid value; opener (refuses network and linked paths, fixed program and argument, no body accepted, API token required); banner and card states, dismissal, clipboard failure. One manual check on Windows that Notepad opens the right file.

**Privacy (ADR-0017):** reads one key of the running user's own settings, the presence of managed settings, and facts about their sessions the app already holds. Nothing new is stored on the server or sent; the dismissal flag in the browser holds no personal data. No new consent is needed. Following the advice makes Claude Code keep transcripts longer, so the texts state that before the user acts. **Help, never evaluate (ADR-0029):** describes the setup; no score, target or judgement of the period chosen.

**Risk: low to medium.** What could go wrong:

- A wrong paste makes `settings.json` invalid (see question 5). The case-specific text and the card's "could not be read" state limit this.
- The card shows "not set" while a managed, project or command-line value applies. The texts say so.
- The user reads it as a guarantee and loses sessions anyway.
- Notepad does not come to the front, or behaves differently on a missing or large file (unverified).
- A new endpoint that starts a program adds attack surface; it takes no input and needs the API token.
- Claude Code can change this behaviour before 1.13.0 is built; check the settings reference again then.

A smaller cut without the open button (card, banner and copy only) removes the only new process start.

## Proposed follow-up issues

Not filed.

1. `feat`: Claude Code session retention card on Settings, with copy and open.
2. `feat`: dismissible Home banner while no retention period is set; record the pattern in the design system. Depends on 1.
3. `feat`: warn when a project the app knows sets a shorter period than the user settings. Depends on 1.
4. `fix`: a report run must not start the deletion of transcripts.
5. `investigation`: let the app write the value after confirmation (new ADR). Only if 1 shows that manual editing fails.

## Sources

- [Settings reference: `cleanupPeriodDays`, `desktopSessionCleanupPeriodDays`](https://code.claude.com/docs/en/settings-reference)
- [Settings files and precedence](https://code.claude.com/docs/en/settings)
- [Claude directory: cleaned up automatically](https://code.claude.com/docs/en/claude-directory)
- [Managed settings](https://code.claude.com/docs/en/managed-settings)
- [Monitoring: retention sweep event](https://code.claude.com/docs/en/monitoring-usage)
- [Claude Code changelog](https://code.claude.com/docs/en/changelog)
- [Copilot CLI session data](https://docs.github.com/en/copilot/concepts/agents/copilot-cli/chronicle), [using session data](https://docs.github.com/en/copilot/how-tos/copilot-cli/use-copilot-cli/chronicle), [configuration directory](https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-config-dir-reference), [changelog](https://github.com/github/copilot-cli/blob/main/changelog.md)
