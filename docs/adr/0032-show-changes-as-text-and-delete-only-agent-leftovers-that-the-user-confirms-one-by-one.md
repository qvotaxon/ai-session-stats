# ADR-0032 – Show changes to the user's files as text, and delete only agent leftovers that the user confirms one by one

## Status

Proposed (2026-12-28). The owner decides on it in the pull request for #261.

## Prologue (Summary)

In the context of Session Insights, where recommendations (#262) could change a repository or the user's setup and the page "This machine" (#349) should clean up what agents leave on the disk, facing the risk that the app damages work, weakens permissions or deletes something that cannot be brought back, we decided for a split in which the app only shows a change to the user's files as text to copy, and deletes only from a closed list of six kinds of agent leftovers that its own scan found, among them the scratchpad of a session that the user says is finished, one item per confirmation and with every rule enforced in the API, to achieve that no recommendation can break a repository or a setting and that a cleanup is checked at the moment it happens, accepting that the user applies every recommendation by hand, that some deletes cannot be undone, and that a cleanup is refused whenever the app cannot tell that it is safe.

## Discussion (Context)

### What the app does outside its data root today

#261 says that the app writes nothing outside its own data root. That is not exact. These exceptions exist, each narrow, and most of them recorded:

- **Delete.** After an Evolve analysis or a Copilot report run, the app deletes the one Copilot session folder that this run created (ADR-0011, `CopilotEvolveSessionCleanup.cs`).
- **Write.** On an explicit opt-in, the app adds three fixed `Edit(...)` deny rules to the user's own Claude Code settings, and removes them again (ADR-0023, `ClaudeProtection.cs`).
- **Through a CLI.** The harness update check has Claude Code refresh its plugin catalog, **Update** on the Harness page has the CLI update the plugin (`HarnessUpdates.cs`), and **Open in Desktop** has Claude Code import a session (ADR-0030).
- **Temporary folders.** Evolve and Copilot reports use empty working folders in the temp folder, and the harness check creates and deletes its own Copilot cache there.
- **Installation.** Setup, the tray and the updater add shortcuts, scheduled tasks and registry values (README, "What is stored, and for how long").

None of them writes in a repository, and none deletes something that the user or their agent made. #262 and #349 would be the first to do so. The README also promises that Evolve "never installs" a skill, and that the user's original sessions "stay where they are".

### Forces

- **Work in progress.** The user, or an agent, may be working in the repository or worktree at that moment.
- **Running sessions are hard to see.** The app has no reliable check for a running session. ADR-0003 uses activity in the last 5 minutes and accepts that a session that is open but idle for longer is not detected. #256 (live agent state) is open. The investigation of #348 (`docs/investigations/agent-disk-usage.md`, question 3) found that the Windows Restart Manager names a process that holds a file, and that Claude Code's session records name running sessions. Claude Code's documentation describes the `sessions/` folder with a small file for each running session ([.claude directory](https://code.claude.com/docs/en/claude-directory)); their fields are not documented. These results come from one machine with one Claude Code version, and the Restart Manager test was one background shell command. Neither signal says that a session is finished.
- **Scratchpads are the largest leftover, and the least understood.** In that investigation they were about 135 of 155 GB in Claude Code's temp folder. A scratchpad holds whatever an agent put there, possibly the only copy of a result or of work in a git clone. The app cannot reliably tell an ended session from an idle one. Claude Code's documentation says that scratchpad files last as long as the session's transcript, and that the operating system can clear them earlier ([.claude directory](https://code.claude.com/docs/en/claude-directory)), so an idle session, or one that is resumed, may still rely on them. For the folders without a session id in their path, only an undocumented transcript field says which session they belong to.
- **Instruction and settings files steer agents.** A skill, `AGENTS.md`, `CLAUDE.md` or a settings file changes what later sessions do. Text suggested by Evolve is written by a model from the user's prompts, so it needs a human reader before it becomes an instruction.
- **Permissions.** Claude Code evaluates deny, then ask, then allow, and a blocking hook goes before an allow rule ([permissions](https://code.claude.com/docs/en/permissions)). A new allow rule therefore removes a question the user would otherwise get, and removing a deny rule, an ask rule or a hook removes a guard.
- **A delete is not repaired by reverting a commit** (ADR-0011).
- **The Recycle Bin is not always possible,** and a file in it still takes up space until the bin is emptied. The goal of #349 is free space, so undo and effect pull in opposite directions.
- **Links.** Folders can hold junctions and symbolic links to other places. ADR-0011 observed that a recursive delete of a folder with a junction inside fails halfway on Windows: files are gone and the folder stays.
- **Git does not see everything.** `git worktree remove` refuses a worktree with changed or untracked files unless it is forced, and refuses a locked one ([git-worktree](https://git-scm.com/docs/git-worktree)). Its documentation names no check for commits that were not pushed. Claude Code's documentation warns that ignored files, such as `.env`, do not count as work when it cleans up a worktree ([worktrees](https://code.claude.com/docs/en/worktrees#clean-up-worktrees)).
- **`git worktree remove` is not a safe delete by itself.** In tests during the review of this ADR (git 2.53.0 on Windows), without `--force`, it emptied the target outside the worktree of a junction in an ignored folder (three of three runs); a second machine got the same result with git 2.51.2 (`docs/investigations/agent-disk-usage.md`, question 9). It also removed a worktree with an untracked file when `status.showUntrackedFiles` was `no`, with an edit in a `skip-worktree` file, and with a nested worktree that held unsaved work in an ignored folder. Pruning the record of a worktree with a detached HEAD made its local-only commit unreachable. `git worktree prune` removes every stale record at once, while `git worktree remove` with the path of a missing folder removes only that record.
- **Running git is new for the app.** The backend starts no git command today. A repository's own git configuration can name programs that git runs; Claude Code's documentation describes this for filter drivers.
- **Who can call the API.** It accepts only local requests with the token (ADR-0001, ADR-0016). Another process of the same Windows user can read that token. The server can therefore require a confirmation step, but cannot prove that a person clicked.
- **Privacy.** ADR-0017 allows only the user's own sessions and asks for data minimisation. ADR-0021 already describes a cleanup audit log. ADR-0029 rules out figures about the person.

Non-goals: this ADR implements nothing (#262 and #349 do), does not define thresholds or what counts as stale (#349), and does not change ADR-0011, ADR-0023, ADR-0030 or the installer. Stopping processes is out of scope, as in #349.

### Options considered

1. **No writes and no deletes: show a diff or a command that the user runs.** Safest for the app, and it needs no new code that can do damage. Chosen for writes: a diff is read in the user's own editor and reviewed in their own git history. It lost for deletes. A copied delete command runs without the app's checks and possibly much later, when a session has started or work was added. The user would also have to repeat the search for each folder by hand, which is what #349 is meant to save.
2. **Act after explicit confirmation, for writes and deletes, with undo where possible.** Chosen for deletes, within a closed list. It lost for writes:
   - in a repository, the app would change files while the user or an agent works there, with formatting, encodings, merge conflicts and hooks to handle;
   - in a personal folder or a settings file, one click would steer every later session, and a wrong write to a settings file can break the CLI. ADR-0023 needed many rules to write three fixed lines safely; free text has no such fixed form.
3. **For a repository, write to a branch or a patch file, never to the working tree.** It lost. A branch still writes to the repository: a commit under the user's name, possibly with signing and hooks, and one more branch to clean up. A patch file in the repository is an untracked file there. The useful part, a change that the user applies with their own tools, is what option 1 gives. It also covers only repositories, not personal folders, settings or deletes.
4. **Allow one narrow write: a new file in the user's personal skills folder, never an overwrite.** This is the strongest case for a write, because nothing existing changes. It lost for now: it breaks the README's promise about Evolve, it puts model-written text into every later session with one click, and copying one file by hand is little work. It can be added later by its own ADR if copying turns out to be a real obstacle.
5. **Clean up automatically, or many items at once.** It lost. A schedule, a threshold or "clean everything" removes the moment at which the user sees what goes. One wrong rule would then reach every folder at once.
6. **Always use the Recycle Bin.** It lost as the only way, because it frees no space until the bin is emptied, and Windows cannot take every file. It stays the first choice where a mistake would lose something that cannot be made again.

## Solution (Decision)

The rules for writes and deletes differ. **Writes: option 1. Deletes: option 2, limited to a closed list.**

These rules are for new actions. The existing actions listed under "What the app does outside its data root today" stay as they are.

### 1. Changes to the user's files are shown, never written

- A recommendation shows its change as text or as a diff, with the name of the file it belongs in. The user can copy it. The app writes, creates or edits nothing in a repository, a personal skills folder, an instruction file or a settings file, and makes no branch, commit or patch file.
- "Applied" is what the user tells the app. The app does not check it by reading the file, unless #262 needs that and says so on the screen.
- A settings snippet comes from a fixed list in the code, never from a model or from session text. It never allows a command that can write, delete, run other code or use the network. It never removes or loosens a deny rule, an ask rule or a hook.
- Text that a model wrote is marked as such.

### 2. What may be deleted

Only these, only when the app's own scan found them, and only when every condition holds:

| Target | Extra conditions | How it goes |
|---|---|---|
| **Agent task output file** of a background shell command, in Claude Code's temp folder | A transcript of one of the user's own sessions records the file, and the Restart Manager says that no process holds it (`docs/investigations/agent-disk-usage.md`, questions 2 and 3). If that cannot be asked, or the path or transcript format is not recognised, it is refused. The session rule of section 5 applies. Output of subagents, monitors and Copilot CLI stays off, because the investigation did not test how to see that it is still being written. | Recycle Bin, or permanent when the user confirms that |
| **Session scratchpad** of Claude Code | It belongs to exactly one of the user's own sessions: its path holds the id of a session that has a transcript, or that one transcript declares it (the investigation, "Source map"). The user confirms that this session is finished. The app refuses it when a running session record names that session, when it holds any `.git` or bare git repository, when a link in it points outside it, or in any other doubt. | Recycle Bin only. If Windows cannot take it, the app deletes nothing. |
| **Agent worktree** that is stale and that git lists | One of the user's own agent sessions created it or ran in it. Not the main worktree, not locked, no submodules. No changed or untracked files, and no commit that exists only locally. No remote means that this cannot be shown, so it is refused. No link anywhere in the tree, ignored folders included, points outside the tree. The checks of section 5 pass. | `git worktree remove`, never with `--force`. Permanent. The branch stays, if it had one. |
| **Leftover worktree folder** without `.git` | It was the working folder of one of the user's own agent sessions, and there is evidence that it was a worktree: a known worktree location, a git record or an earlier scan. A session that ran in the folder is not enough. A folder with a `.git`, also one that points nowhere, is refused, because unsaved work cannot be checked; this is stricter than the investigation (question 6 and strategy step 9). Without git the app cannot tell whether work is left in the folder. | Recycle Bin only. If Windows cannot take it, the app deletes nothing and shows the folder so that the user can look. |
| **Stale git record** of a worktree whose folder is gone | One of the user's own agent sessions created the worktree or ran in it. The drive is present, so that an unplugged disk is not read as "gone". The record is not locked, its HEAD is reachable from a branch, a tag or a remote ref, and the folder is still missing when the server checks again. | `git worktree remove <missing path>`, never with `--force`. It removes only this record, one per confirmation. |
| **Build folder** named `bin`, `obj` or `node_modules` | It is in a linked worktree, never the main worktree, that one of the user's own sessions used. Git ignores it, and it holds no tracked file. The separate consent of #349 is given. | Permanent. A build makes its own output again, but nothing else that was put there. |

### 3. What may never be written or deleted

- The CLIs' session transcripts, session state and history, with the one exception of ADR-0011.
- Settings, permission rules, hooks and sign-in files of a CLI, with the one exception of ADR-0023.
- Source files, the main worktree, and branches, commits, stashes, tags and remotes. The app never pushes, resets, cleans or forces.
- Anything outside the six targets above, also when it is large. The app may show its size.
- A drive root, the user's profile folder, the temp folder itself, or a folder that contains one of these, a repository, a nested worktree or the app's data root.
- A network location, a folder that belongs to another Windows user, or a target that is a link or lies under one.

An addition to section 2 or an exception to section 3 needs a new ADR or an amendment, not only an issue.

### 4. Confirmation

- One confirmation for one item. No "select all", no schedule, no automatic cleanup, and no delete from a notification: a notification only opens the page.
- Before the click the user sees the full path, the size, the number of files, the last session and its time, and whether it is **permanent** or goes to the Recycle Bin. For a worktree the app also names the ignored files that go with it, such as `.env`, apart from build folders, because git does not count them as work.
- For a scratchpad the app shows when it was last used: the later of the last write in the folder and the last activity of its session. The user confirms for that one folder that the session is finished. The confirmation says that the app cannot reliably tell an ended session from an idle one, that a finished session can still be resumed later and then finds its scratchpad gone, and that emptying the Recycle Bin is final.
- For a build folder the confirmation says that files which a build did not make, such as an ignored local database, are lost too.
- For a stale git record the confirmation says that a worktree folder that was moved loses its link to the repository, and that `git worktree repair` restores it only before the record is removed.
- The Recycle Bin text says that the space is free only after the bin is emptied.
- The app never changes silently from the Recycle Bin to a permanent delete. If the bin turns out to be impossible, nothing is deleted; only where section 2 allows a permanent delete does the user get a new question.
- The form follows "Destructive actions" in `docs/design-system/patterns.md`.

### 5. Rules that the API enforces

The interface shows these rules; the API applies them, also when a request does not come from the interface.

1. **Two steps.** The first request names an item from the latest scan by its id. The server works out the plan (paths, sizes, way of deleting, or the reason for a refusal) and returns it with a plan id that works once and expires after a short time. The second request holds only that plan id and, for a scratchpad, the user's statement that the session is finished; without it nothing is deleted. No request ever holds a path, a command, a pattern or a `force` flag.
2. **Checked again just before the delete.** The server repeats every condition. If something changed since the plan, it deletes nothing and answers with a conflict, and the user sees a new plan.
3. **Refuse when unsure.** An unreadable file, a git error, an unknown state, a path or transcript format that the app does not recognise, or a missing git means no.
4. **The app checks for unsaved work itself.** The result does not depend on the user's git configuration, such as `status.showUntrackedFiles`. The app refuses a worktree with a `skip-worktree` or `assume-unchanged` file, and any target with a `.git` file or folder or a bare git repository below it, other than the worktree's own.
5. **Never under a running session.** The app refuses when a session, a report or an Evolve run was active in the target, with at least the 5 minutes of ADR-0003 as the limit, when git has the worktree locked, or when a file is in use. For a scratchpad and a task output file, the app refuses when the session that owns it was active within that limit, or when a running session record names it. An open session that has been idle for longer may not be noticed. The confirmation therefore says when the last activity was and asks the user to close sessions in that folder. #349 uses the signals of the #348 investigation, and the better signal of #256 when there is one. They can only add a reason to refuse.
6. **Links.** What a link points to is never opened, measured or deleted. The app looks through the whole tree first and refuses a target with a link that points outside it. It never removes such a link to make the target deletable; this decides strategy step 8 of the investigation. It matters most for a worktree, which git deletes, because git follows a junction. A link that stays inside the target is removed as a link where the app deletes itself, and the delete goes through the tree, because the recursive delete of ADR-0011 stops halfway at a junction. To decide whether a link points outside, the app compares fully resolved long paths, because a short 8.3 name compared with the long one gives false answers.
7. **Git** is started by the server with fixed arguments and a full path to the program, and in such a way that the repository's own configuration cannot make it run another program. If that cannot be ensured for a repository, the target is refused. > TODO: confirm in #349 how this is done for the commands it needs.
8. **One at a time.** Only one delete runs at a time. A failure stops the action, and the answer says what was already deleted, what is left and, if known, which process holds the file.

### 6. Undo

- **Recycle Bin:** the user restores it in Windows. The app has no Undo button, because it cannot promise that the restore works.
- **Worktree:** the branch stays, if it had one, so its commits can be checked out again. A detached HEAD leaves no branch; the worktree is only removed when its commits exist elsewhere. The ignored files are gone.
- **Stale git record:** removing the one record cannot be undone. Its commits stay on their refs.
- **Scratchpad:** restore it from the Recycle Bin. Emptying the bin is final.
- **Build folder:** build again. Files that a build did not make cannot be brought back.
- **Permanent delete of a task output file:** cannot be undone, and the confirmation says so.

### 7. Audit log

- Every attempt gets two entries in the cleanup audit log of ADR-0021 (item 4), with the fields that ADR names: the kind of action, the time, the number of items, the bytes freed and the outcome. The first says "started"; the second gives the outcome, including refused and failed. File and folder names are added only with the file-and-folder consent. Retention is the 12 months of ADR-0021.
- The app only appends and never edits an entry. The "started" entry is written before the delete; if it cannot be written, nothing is deleted. Attempts run one at a time, so an outcome belongs to the "started" entry before it. A "started" entry without an outcome shows that the app stopped halfway.
- The user can read, export and delete the log in Settings (ADR-0021). It is a list of actions, never a figure about the user or a view of when they work (ADR-0029). The application log gets no paths of deleted items.
- The log uses the database of #252, but no slice of #252 builds it, so it needs its own issue or belongs to #349. Removing that database for another record kind must not take audit entries with it. The user can still delete the log, or all data, at any time. No delete ships before the log exists.

### 8. How the effect is measured

- **Delete:** the app reports the bytes it removed and reads the free space again. For the Recycle Bin it reports no freed space.
- **Recommendation:** #262 compares its own metric before and after the date on which the user said it was applied. The result is about the change, not about the person (ADR-0029).

### What each part means for the user

| | What the user notices |
|---|---|
| Recommendations | "Copy" instead of "Apply for me". Nothing in a repository or setting changes unless the user does it. |
| Cleanup | A button per item, with what goes and whether it can come back. Some items show a reason instead of a button. For a scratchpad the user also says that the session is finished. |

## Consequences (Results)

Positive:

- A fault in a recommendation cannot damage a repository, a settings file or the user's permissions, because there is no code that writes there.
- Deletes are limited to things an agent left behind, and the checks run at the moment of deleting.
- #262 can start: showing text or a diff is what it may already do before this decision.
- The README's promises about Evolve and about the user's sessions stay true.

Negative:

- The user applies each recommendation by hand. Some will not do it, and "applied" rests on their word.
- The app gets code that deletes folders with possible work in them. It needs the same review as ADR-0011, with a test for each rule that fails when the rule is removed.
- Cleanup will refuse often: repositories without a remote, unpushed work, locked worktrees, links that point outside the target, scratchpads with a git repository in them or too large for the Recycle Bin, and anything unclear. That is intended, and it limits how much space the page can free.
- A scratchpad can be deleted while its session is only idle, because that rests on the user's word. That session then loses its files until the user restores them.
- One item at a time is slow for someone with dozens of old worktrees.
- An idle but open session may not be noticed, and a small gap stays between the last check and the delete. ADR-0011 and ADR-0023 accept such a gap as well.
- A process of the same Windows user that has the token can ask for a plan and confirm it. The closed list, the checks and the log limit the harm. This is the trust boundary of ADR-0001.
- Cleanup waits for the audit log, which needs the database of #252 and its own work.

Follow-ups:

- Accept, change or reject this ADR. Owner: the repository owner. Trigger: the pull request for #261.
- Update the README ("Outside that folder") and add this ADR and the delete actions to the scope in `SECURITY.md`. Owner: whoever implements #349. Trigger: the pull request that ships the first delete.
- Settle the lawful basis of the audit log and of the scan results. ADR-0021 chose legitimate interest for the core metrics, later replaced it with consent for the usage history, and names no basis for machine records without names. This is open and noted in #854. > TODO: confirm. Owner: the repository owner. Trigger: before #252 or #349 stores the first machine record.
- Test on Windows in #349: whether the server, which runs as a scheduled task, can use the Recycle Bin and can tell beforehand that an item does not fit; that `git worktree remove` keeps the branch; what it does with ignored files; that `git worktree remove <missing path>`, without `--force`, removes only that record and leaves other stale records; that the app's link check finds every junction and symbolic link that points outside a worktree before git runs; and that recycling a folder and emptying the bin, and the app's own delete, remove links, such as those inside `node_modules`, as links and leave their targets alone. For scratchpads and task output also: whether the server can refuse beforehand when the Recycle Bin cannot take a folder, so that Windows never deletes it permanently instead; recycling and restoring a folder with very many files and paths longer than 260 characters; and that the Restart Manager check and the running session records work from the server. > TODO: confirm. Owner: whoever implements #349. Trigger: before the matching target is switched on.
- Build the cleanup audit log: in its own issue or as part of #349. Owner: the repository owner decides which. Trigger: before #349 ships a delete.
- Follow this ADR where it is stricter than the investigation of #348 (a `.git` that points nowhere, links that point outside). Owner: whoever implements #349. Trigger: the plan for #349.
- Reconsider option 4, a new file in the personal skills folder. Owner: the repository owner. Trigger: users say that copying is the reason they do not apply a recommendation. It needs its own ADR.
