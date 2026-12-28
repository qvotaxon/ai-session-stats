# Investigation: where agents leave files on disk on Windows

- Status: research done, waiting for review. The open points are under "Unknowns".
- Date: 2026-12-28
- Issue: qvotaxon/ai-session-stats#348
- Epic: qvotaxon/ai-session-stats#247
- Feeds: #349 (the "This machine" page)
- Scope: investigation only. No product code changes, no package added.

## Summary

- Claude Code keeps its temporary files under `%TEMP%\claude\`. On the machine studied that folder held about **155 GB in 1.9 million files** (logical size, hard links counted once per link; size on disk and what a delete frees can differ, see question 7). Scratchpads were the largest part (about 135 GB), then task output (about 20 GB, one file of 5.4 GB).
- Task output is easy to tie to a session and to the command that started it: the transcript records the task id and the output path.
- A running writer can be named without elevation with the Windows Restart Manager.
- **`git worktree remove` can delete files outside the worktree**: through a junction in an ignored folder it emptied the junction's target, with exit code 0 and no warning (question 9).
- A failed `git worktree remove` leaves a folder that git no longer lists. It does **not** always lack `.git`, so "no `.git`" alone is not a safe signal.
- Copilot CLI's disk use is mainly its session state and its own installed versions, not task output.

## Method and evidence

Observed on one Windows 11 machine (NTFS, not elevated) with Claude Code 2.1.358, GitHub Copilot CLI 1.0.129 and git 2.51.2. Only the running user's own files were looked at, for names, sizes, times and field names. No new Copilot CLI session was started. Evidence is marked as one of:

- **Run**: observed or executed on that machine.
- **Changelog**: the public Claude Code changelog, or the changelog shipped with Copilot CLI. Not reproduced.
- **Docs**: public documentation read for this investigation. Not reproduced.
- **Unknown**: not established. Listed again under "Unknowns".

Sizes are logical file sizes, hard links not deduplicated, unless stated otherwise. They are decimal (1 GB = 10^9 bytes) unless GiB is written, and are a snapshot of one heavily used machine, not typical values. Test files and test repositories were made in a scratch folder. In test repositories made for questions 6 and 9, `git worktree remove` was run on test worktrees; only files those tests had created were deleted.

Placeholders: `<project>`, `<session-id>`, `<task-id>`, `<repo>`, `<name>`, `<n>`.

## Source map

### Claude Code

| What | Where | Measured | Removed by |
|---|---|---|---|
| Task output | `%TEMP%\claude\<project>\<session-id>\tasks\<task-id>.output` | 19.8 GB, 2,769 files; largest 5.4 GB | something removes it after about four weeks, see question 1 |
| Scratchpads | `%TEMP%\claude\<project>\<session-id>\scratchpad\` and `%TEMP%\claude\s\<n>\scratchpad\` | 23 GB and 112 GB; 1.9 million files together | Docs: with the transcript, after `cleanupPeriodDays` |
| Transcripts | `%USERPROFILE%\.claude\projects\` | 3.9 GB | Docs: after `cleanupPeriodDays` (default 30) |
| Running sessions | `%USERPROFILE%\.claude\sessions\<pid>.json` | 6 files | not measured |
| Worktrees | `<repo>\.claude\worktrees\<name>\` | see question 5 | see question 5 |

**Retention exception (Docs).** From Claude Code 2.1.248 the sweep keeps the transcript of a session started, or last continued, in Claude Desktop or Cowork at any age, unless `desktopSessionCleanupPeriodDays` sets a limit; the docs list cases, such as `cleanupPeriodDays` in managed settings, where `cleanupPeriodDays` applies to them after all. A scratchpad goes with its transcript, so those stay too.

The temp folder can be moved with `CLAUDE_CODE_TMPDIR` (Docs, Changelog 2.1.5). On Windows Claude Code then uses `<CLAUDE_CODE_TMPDIR>\claude\` (Docs), with no user part in the path. **Inferred, not tested:** if several accounts set the same override, they share that folder.

**Whose are the `s\<n>\` scratchpads?** The path carries no session id (Run). A transcript names it in an `attachment` line of type `environment`, in the field `attachment.snapshot.scratchpadDirectory`. To attribute a folder, only that field of the line is read. Of 183 `s\<n>\` folders, such lines cover 88, which hold all the bytes; the other 95 hold no files. 87 are declared by one session and 1 by several. A plain mention of the path is not ownership: counting every mention, 9 of the 88 are named by more than one session. The rule: a folder belongs to the session whose transcript declares it in that field; with no declaration, or more than one, show it as unknown or shared. The line is internal to Claude Code and not documented.

### GitHub Copilot CLI

| What | Where | Measured | Removed by |
|---|---|---|---|
| Session state | `%USERPROFILE%\.copilot\session-state\<session-id>\` | 1.34 GB, 137 sessions; largest 314 MB, median 0.3 MB | the user ("Delete old sessions", Changelog) |
| Installed CLI versions | `%LOCALAPPDATA%\copilot\pkg\` | 1.9 GB | Changelog 0.0.388, 1.0.40: old versions cleaned up during auto-update |
| Large tool output | `%TEMP%\copilot-tool-output-*.txt` | none present | Unknown |
| Process logs | `%USERPROFILE%\.copilot\logs\` | 0.3 MB | Changelog 1.0.52: old files pruned at startup |
| Worktrees | `<repo>.worktrees\<branch>\` | see question 5 | the user |

## Answers

### 1. Claude Code: task output folder, encoding, cleanup, versions

**Folder (Run, Docs).** `%TEMP%\claude\<project>\<session-id>\tasks\<task-id>.output`. The docs name `%TEMP%\claude\` as the Windows temp folder. `<session-id>` is the id of the transcript.

**`<project>` has two forms (Run).**

| Form | Written by (from the transcript line that started the task) | Dates seen |
|---|---|---|
| The project path with separators replaced by `-`, like the folder under `.claude\projects\` | 2.1.302 | 30 November to 2 December 2026 |
| 16 hexadecimal characters | 2.1.334, 2.1.355, 2.1.357, 2.1.358 | from 2 December 2026 |

So the form changed somewhere after 2.1.302 and at or before 2.1.334. The changelog for 2.1.317 says that on Windows the scratchpad and other temporary paths no longer grow with the length of the project path (in sessions not started by Claude Desktop). That is very likely this change; it was not tested with 2.1.317 itself. The hexadecimal form is tied to the project: each of 24 such folders held sessions of one transcript project folder only (one transcript folder had two). Its algorithm is **Unknown**; MD5, SHA-1 and SHA-256 of the obvious inputs did not match. A scanner should therefore not compute the folder name, but find sessions by `<session-id>` or read the path from the transcript.

**Task ids (Run).** A 9-character id starting with `b` belongs to a background shell command or a monitor. A 17-character id starting with `a` belongs to a subagent. Subagent output files written by 2.1.334 and later were all empty (1,690 of 1,690); some written by 2.1.302 had content, up to 4.5 MB. The subagent's own transcript holds its work.

**Does the CLI delete them?** Task output does disappear. Who removes it is not shown.

- Run: the transcripts were matched back to the files. Of the shell and subagent tasks they record:

  | Task started | Shell tasks with output | Subagent tasks with output |
  |---|---|---|
  | 0 to 21 days ago | 666 of 667 | 1,252 of 1,285 |
  | 22 to 28 days ago | 189 of 201 | 495 of 554 |
  | 29 days ago or longer | 0 of 27 | 0 of 221 |

  Nothing older than 28 days is left, which fits removal by age. The default `cleanupPeriodDays` is 30 (not set on this machine), so the cutoff does not match it exactly.
- Run: the oldest task output was 28.4 days old and the oldest main transcript 28.5 days, so both stop at about the same age. Output also goes while its transcript stays: in 2 sessions that still had a transcript and newer output, all 53 outputs of tasks started 29 days ago or longer were gone.
- **Likely, not proven:** Claude Code's own retention sweep removes it.
- Docs: the retention sweep removes scratchpads together with the transcript, after `cleanupPeriodDays`. The list of swept paths does not name the temp `tasks\` folder (its `tasks/` entry is the task lists under `.claude\`). The operating system may clear the temp folder.
- Changelog: 2.1.354 fixed command and monitor output staying in temp after a normal exit of a session without persistence; 2.1.323 fixed temporary files of a session that had changed directory being left behind when the session expired under `cleanupPeriodDays`.
- **Unknown**: whether Claude Code or something else removes the older output, and the exact rule.

**Size cap.** Changelog 2.1.77: background shell commands are killed when their output exceeds 5 GB. Run: one file of 5,380,026,349 bytes exists, just over 5 GiB, its task is recorded as `killed` (no reason text was found, so that the cap was the reason is inferred from the size), and the file is still on disk. The cap is per task; it does not limit the total.

**Versions that changed behaviour (Changelog).**

| Version | Change |
|---|---|
| 2.1.77 | Background shell tasks are killed above 5 GB of output |
| 2.1.203 | Windows: task output no longer replaced by an empty file after `/clear` |
| 2.1.304 | A large command output file is no longer deleted when it cannot be copied to the session's `tool-results` folder |
| 2.1.323 | Temp files of expired sessions that had changed folder are removed |
| 2.1.354 | Sessions without persistence no longer leave task output behind |

### 2. Tying a task output file to its session and command

**Yes, without reading the output (Run).**

- The session is the folder name. Not every folder has a main transcript: 36 of the session folders under `%TEMP%\claude\` had none.
- The transcript of that session (or of one of its subagents) has a tool result with the task id: `toolUseResult.backgroundTaskId` with `backgroundOutputPath` (shell commands), `toolUseResult.agentId` with `outputFile` (subagents), or `toolUseResult.taskId` (monitors).
- The tool result answers a tool call in the same transcript; that call's input holds the command. For shell commands this was checked: 894 of 895 recorded background tasks led to a tool call with a `command` input.
- The same line carries the CLI `version` and a `timestamp`.

Of 2,767 output files, 2,724 (98%) were matched this way. The other 43 had no matching line; why was not examined. Reading the command means reading transcript content, which the app already does for the user's own sessions; it never needs the output file's content.

### 3. Is the file still being written?

Tested on a background shell command that wrote one line a second (Run):

| Signal | While running | After it ended |
|---|---|---|
| Restart Manager holders of the file | 3 (the shell and its child) | 0 |
| Opening it with `FileShare.Read` | fails with `0x80070020` (sharing violation) | not tested |
| Size over 3 seconds | grew | not tested |
| Last write time | seconds old | not tested |

- The Restart Manager is the best signal: it is direct, needs no elevation, and also works for a silent command that still holds the file. A query that found holders took about 0.24 to 0.27 s, one that found none 14 to 23 ms.
- Growth alone misses a command that is quiet for a while.
- Avoid the open probe: it takes a handle of its own on the agent's file.
- For a subagent the output file is empty, so none of this applies; watch its transcript instead.
- Whether the **session** is running can be read from `.claude\sessions\<pid>.json`, which has `sessionId`, `pid`, `procStart` and `status` (`busy` and `idle` were seen). All six files matched a live process. This file is internal to Claude Code and not documented, so treat it as a hint. `procStart` allows a check against a reused process id.

### 4. Copilot CLI

No new session was run; this is what earlier sessions left (Run).

- **Large tool output** goes to `%TEMP%\copilot-tool-output-<...>.txt`. The session logs name 1,261 such files between 21 September and 15 December 2026. None of them exists now. Who removed them is **Unknown**.
- **Session state** is the main store: `events.jsonl` (585 MB together, largest 59 MB), a `files\` folder with files the agent kept there (build outputs such as `.dll` and `.pdb`, archives, a single `.bak` of 295 MB), `checkpoints\`, `rewind-file-snapshots\` and `session.db`.
- **Installed versions** under `%LOCALAPPDATA%\copilot\pkg\` were the largest Copilot item, with several versions side by side. Changelog 0.0.388 and 1.0.40 say that old package versions are cleaned up during auto-update; how many are kept was not examined.
- Changelog: a version before the installed one fixed code search indexes of removed repositories and worktrees that "could grow to tens of gigabytes".
- No per-task output file that grows without limit, comparable to Claude Code's, was found. Whether the spill files have a size cap is **Unknown**.

### 5. Where worktrees are created

**Claude Code (Docs, Run).** By default `<repo>\.claude\worktrees\<name>\`, on a new branch `worktree-<name>`, for `--worktree`, the `EnterWorktree` tool, subagents with worktree isolation and background sessions. Subagent worktrees seen here were named `agent-<id>`. A `WorktreeCreate` hook can put them elsewhere. The docs describe a sweep that removes subagent and background-session worktrees older than `cleanupPeriodDays`, but keeps those with changed or untracked files or unpushed commits (ignored files do not count).

**Copilot (Changelog, Run).** By default `<repo>.worktrees\<branch>\`, next to the repository, with `/` in the branch name turned into `-`. The setting `worktreePathTemplate` (1.0.87) changes it. 13 sessions on this machine ran in such a folder, all started by the VS Code agent host.

The Copilot CLI's runtime library also contains the name `copilot-worktrees`, next to code of its agent host. No session on this machine used such a folder, and what it is for is **Unknown**.

**By hand.** `git worktree add` can create one anywhere. `git worktree list` in each known repository is the only complete list of registered worktrees.

### 6. Leftover worktree folders

Run, in a test repository (git 2.51.2 for Windows):

| Case | `git worktree remove` | Folder | `.git` file | Listed by git |
|---|---|---|---|---|
| A. An ignored file is held open without sharing | fails, `Invalid argument` | stays | gone | no |
| B. The same, with a locked file that sorts before `.git` | fails, `Invalid argument` | stays | **stays**, pointing to a removed admin folder | no |
| C. A process has its current directory inside it | fails, `Permission denied` | stays | gone | no |

So a failed remove does drop the registration: the worktree is no longer listed and `git worktree prune` has nothing to report. What stays behind depends on how far git got. In case B `.git` is still there, and `git rev-parse` fails with "not a git repository".

**Signal.** A folder is a leftover candidate when it is not a working checkout (no `.git`, or a `.git` file whose `gitdir` target does not exist) **and** something shows it was a worktree: it is a direct child of `.claude\worktrees\` or of `<repo>.worktrees\`, or it was once in `git worktree list`.

**False positives of "a session `cwd` without `.git`"** (Run):

- a folder that never was a repository, but where a session ran;
- a subfolder of a repository, which has no `.git` of its own.

**A trap for Claude's default location (inferred, not tested there):** the folder is inside the main checkout, so asking git from a leftover there would find the parent repository and look healthy. The test worktrees were next to their repository; a separate check on a plain subfolder of the test repository showed git finding the parent repository. Check the worktree folder itself for `.git`; do not rely on `git rev-parse` walking up.

A `cwd` that no longer exists is not a leftover: the folder was removed successfully.

### 7. Measuring sizes

Run, warm or partly warm file cache (a cold cache could not be produced without elevation):

| Tree | Method | Time |
|---|---|---|
| `node_modules`, 29,063 files, 361 MB | enumerate directories and sum the sizes | 0.7 s first, 0.18 s repeated |
| same | plus `GetCompressedFileSizeW` per file | 1.5 s |
| same | plus opening each file (to count hard links) | 1.4 s |
| all Claude worktrees of one repository, 49,736 files, 913 MB | enumerate | 0.5 s repeated |
| `%TEMP%\claude`, 1.9 million files, 155 GB | enumerate | 68 s |

- **Do not follow links, but do count the other reparse points.** A junction or symbolic link has a name-surrogate reparse tag (bit `0x20000000`); following it counts files twice or leaves the tree. `node_modules` had 2,217 junctions (tag `0xA0000003`), the worktrees 2,604. But many ordinary files also carried the reparse point attribute, with a cloud-files tag (`0x9000601A`): 28,944 in the worktrees (361 MB) and 1,161,769 in the temp folder (12 GB). Skipping everything with the attribute misses them; a first pass here did, and reported 143 GB instead of 155 GB. Why these files carry the tag was not established.
- **Long paths exist.** A first pass over the temp folder failed on a path longer than 260 characters. Use long path support or the `\\?\` prefix.
- **Logical size and size on disk differ.** For `node_modules`: 361 MB logical, 445 MB when each file is rounded up to 4 KiB clusters.
  - `AllocationSize` is the size on disk (Docs): `FILE_ID_BOTH_DIR_INFO`, which comes with a directory enumeration through `GetFileInformationByHandleEx`, or `FILE_STANDARD_INFO` for one file. Not tested here.
  - `GetCompressedFileSizeW` covers compressed and sparse files only; here it returned the logical size.
- **Hard links.** At least 2,533 files in the worktrees had more than one link. Deleting such a file frees nothing while another link exists, so "space you get back" can be lower than the size of the folder.
- **Interval (recommendation, not a measurement).** See the strategy below.

### 8. Naming what blocks a delete

The Restart Manager (`rstrtmgr.dll`: `RmStartSession`, `RmRegisterResources`, `RmGetList`, `RmEndSession`) from a process that was not elevated (Run). Only its query functions were used; nothing was shut down and no delete was attempted.

| Case | Result |
|---|---|
| A file this test held open without sharing | the holding process: id and name |
| The same file after closing it | no holders |
| A live task output file | the processes writing it |
| A directory that is a process's current directory | `RmGetList` error 5 (access denied) |

- Files can be named; **directories cannot**. A process that only has its current directory inside a folder (case C above) was not found this way. Naming it is **Unknown**.
- `RmGetList` answers for all registered files together, not per file. The docs warn that registering is expensive and ask to group files. So register the files of a folder in one call, and narrow down only when there is a holder.
- Holders owned by another user or running elevated were not tested.

### 9. Junctions in a worktree

Added after the issue's questions, because it decides how #349 may delete.

**Run** (git 2.51.2.windows.1, NTFS, `core.symlinks=false`, not elevated). Fresh test repository; every junction pointed at a new test folder next to the repository and the worktrees. Each target held two files, one of them in a subfolder. `git status --porcelain` counted 0 lines before every removal except the marked case.

| Case | Command | Result | Files in the target after |
|---|---|---|---|
| Junction inside an ignored folder | `git worktree remove` | exit 0, no message, worktree gone | **0 of 2**, the subfolder is gone too |
| The ignored folder is itself a junction | `git worktree remove` | exit 0, no message, worktree gone | **0 of 2** |
| No junction (control) | `git worktree remove` | exit 0 | 2 of 2 |
| Junction not ignored (1 status line) | `git worktree remove` | refused: modified or untracked files | 2 of 2 |
| The same | `git worktree remove --force` | exit 0 | **0 of 2** |

In every case the target folder itself stayed; only its contents were deleted.

- **Reported, not verified here:** another session saw the first case on git 2.53.0.windows.1. No other git version than 2.51.2 was tested.
- **Changelog, Docs:** Claude Code 2.1.205 fixed its own worktree removal on Windows deleting files outside the worktree through a junction or directory symlink, and the docs say it now deletes only the link. That is about Claude Code's removal, not about running `git worktree remove`.
- **Junctions are common (Run):** the temp folder held 104,700. None resolved outside `%TEMP%\claude\`: 104,698 stayed inside their own session folder and 2 were dangling. In the worktrees of one repository, the 2,604 junctions under `.claude\worktrees\` and the 11,228 in its other registered worktrees all resolved inside their own worktree. So the dangerous case, a link that leads outside, was not found here; the test above shows what it would do.
- **Compare full paths (Run).** `%TEMP%` was given in 8.3 short form on this machine. Comparing it as text with long target paths wrongly reported most of those junctions as pointing outside.
- **Consequence for #349:** an empty `git status` does not make a worktree safe to remove. Walk the folder without following links, resolve every junction and symbolic link, bring both the target and the folder to full long form, compare them without regard to case, and do not remove anything while one points outside the folder being removed. Do this again directly before the removal.
- **Not tested:** directory symbolic links (`mklink /D` needs a privilege this account does not have), file symbolic links, other git versions, `core.symlinks=true`, `git clean`, and how PowerShell's `Remove-Item` or .NET's `Directory.Delete` treat junctions.

## Recommended scan and watch strategy

1. **Roots to scan:** `%TEMP%\claude\`, or `<CLAUDE_CODE_TMPDIR>\claude\` when that is set, including `s\`; `%TEMP%\copilot-tool-output-*`; `.claude\projects\`; `.copilot\session-state\`; `%LOCALAPPDATA%\copilot\`; and per repository known from session `cwd` values, `.claude\worktrees\` and `<repo>.worktrees\`. Count only folders owned by the running user (ADR-0017): an overridden temp folder can be shared. The scan itself reads only names, sizes and times; it opens no file.
2. **Show scratchpads separately and first.** They were nearly seven times the size of the task output, so a page that only shows task output misses most of the space.
3. **Map folders to sessions** by the session id in the path, never by computing the `<project>` folder name, and accept both forms. `s\<n>\` has no session id: read `attachment.snapshot.scratchpadDirectory` from the transcripts, and nothing else of that line, as described under "Source map". Keep an "unknown session" group for folders without a transcript or a single declaration.
4. **Full scan:** in the background, one tree at a time, at most once a day and on request; keep the last result with its time. A scan of this machine takes about a minute. This departs from #349, which asks for a scan "every few minutes and on request": walking about 1.9 million files that often would keep the disk busy for a large part of the time. The free-space check and the watch of step 5 can run at that pace instead. #349 has to accept or reject this.
5. **Watching growth:** list the `tasks\` folders of running sessions every 30 to 60 seconds and compare sizes. Ask for each file's size directly: NTFS can report a stale size in a directory listing while a file is open (the test here did not rule this out). This is a few files, not a full scan. A file system watcher on the temp root would also see every scratchpad change and is not needed.
6. **Warn on** one large task output file, and on low free disk space. The notification holds only the source, neutral text and at most the project label: no command, transcript text, session title or path (`windows-notifications.md`). If the app shows the command at all, it shows it inside the app, reads it from the transcript on demand, and does not store or log it.
7. **Before offering a delete** (#349): check holders with the Restart Manager, list every junction and symbolic link inside it and never delete through one (question 9; compare both paths in full long form, without regard to case), and report what could not be deleted and why.
8. **Never remove a folder or worktree without first checking it for links.** This also holds for `git worktree remove`. Bring both paths to full long form and ignore case before deciding inside or outside. When a link points outside the folder, warn and remove the link itself first, or leave the folder alone.
9. **Leftover worktrees:** apply the signal of question 6, and call them candidates, not leftovers.
10. **When measuring,** skip only name-surrogate reparse points.

The intervals and thresholds are proposals for #349, not measured limits.

## Unknowns

- What removes task output after about four weeks, and by which rule.
- The algorithm of the 16-character project folder name, and the exact version that introduced it (2.1.317 is likely).
- What `%TEMP%\claude\s\<n>\` is numbered by, and which version started it.
- What Copilot's `copilot-worktrees` folder is, if it is a second worktree location.
- Who removes Copilot's tool output files, and whether they have a size cap.
- What a new Copilot CLI session writes today; only existing files and public text were used.
- How to name a process that only has its current directory in a folder.
- How other git versions and other delete functions treat junctions and symbolic links (question 9).
- Why many files carry a cloud-files reparse tag.
- Restart Manager behaviour for elevated or other users' processes.
- Cold-cache scan times, and cost on other disks.

## Sources

- Claude Code changelog: <https://github.com/anthropics/claude-code/blob/main/CHANGELOG.md>
- Claude Code docs, the `.claude` directory (retention, temp folder, scratchpad): <https://code.claude.com/docs/en/claude-directory>
- Claude Code docs, worktrees: <https://code.claude.com/docs/en/worktrees>
- Copilot CLI: `changelog.json` in the installed package, and <https://github.com/github/copilot-cli/blob/main/changelog.md>
- Microsoft Learn: [`FILE_ID_BOTH_DIR_INFO`](https://learn.microsoft.com/windows/win32/api/winbase/ns-winbase-file_id_both_dir_info), [size of a sparse file](https://learn.microsoft.com/windows/win32/fileio/obtaining-the-size-of-a-sparse-file), [`RmRegisterResources`](https://learn.microsoft.com/windows/win32/api/restartmanager/nf-restartmanager-rmregisterresources)
