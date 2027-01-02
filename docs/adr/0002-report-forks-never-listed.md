# ADR-0002 – Report-run forks are never listed as sessions

## Status

Accepted (2026-01-10)

## Prologue (Summary)

In the context of reports produced by resuming a session in its CLI, where `claude --fork-session` creates a new session file and Copilot resumes in place, facing forks that would show up as sessions of their own and could be reported on again, and a Copilot report turn that would pollute the metrics of the original session, we decided for several independent layers, any one of which hides a fork, with the Copilot report turn, and everything until the next real user message, excluded from the original session's tokens, tools, hooks, turns and subagents, to achieve that forks never appear, even after a restart, accepting that a genuine session that starts with exactly the report prompt is hidden.

_Prologue added when this record was converted to the Alexandrian template (#102). It restates the record below and changes no decision._

## Discussion (Context)

A report is produced by resuming the session in its CLI. `claude --fork-session` creates a **new** session file that
copies the history and ends with the report prompt. Left alone it would show up as a session of its own and, worse,
could be reported on again. Copilot resumes in place, so its report turn pollutes the metrics of the original instead.

## Solution (Decision)

Several independent layers; any one of them hides a fork:

1. The `session_id` returned by a Claude run is added to `excluded-sessions.json` (persisted under the data root) **before** the run is marked finished.
2. Heuristic: a Claude session whose first human message is the report prompt (or whose last human message is the prompt and that line came from the SDK entrypoint) is a fork and is dropped.
3. Race safety: while any report run is active, session files that are new to the index are held back until the run ends, so a fork cannot flash into the list before layer 1 records it.
4. `GET /sessions/{id}` and report start go through the same index, so an excluded id gives 404 and can never be reported.
5. Copilot: the report prompt turn (and everything until the next real user message) is excluded from tokens, tools, hooks, turns and subagents.

## Consequences (Results)

- Forks never appear, even after a restart, and exclusion survives deletion of the index (it is a file, not memory).
- A genuine human session that starts with exactly the report prompt is hidden. Accepted: it is indistinguishable from a fork.
- The exclusion file grows by one GUID per Claude report run. Negligible.

## Amendment 2026-11-30: Claude report runs are locked down and no longer persist the fork (#52)

Claude report runs now start the CLI with `--tools ""`, `--strict-mcp-config`, `--settings {"disableAllHooks":true}` and `--no-session-persistence`, next to `--resume <id> --fork-session --output-format json`. The report needs only the resumed context, so it gets no tools, no MCP servers and no hooks (hooks firing during a report also inflated harness heartbeat statistics). `--tools`, `--settings` and the MCP configuration are not restored on resume, so they are passed on every call.

A local experiment with Claude Code CLI 2.1.302 showed that `--no-session-persistence` combines with `--resume --fork-session`: the run succeeds, the JSON output still contains a `session_id`, and no new `.jsonl` is written under the Claude projects folder. The same command without the flag writes the fork's `.jsonl`. Forks are therefore no longer persisted by Claude report runs, which narrows the Discussion above but changes no decision.

Layer 1 stays: the returned `session_id` is still added to `excluded-sessions.json` before the run is marked finished. It is harmless when no file is written, and it keeps older forks hidden. Layers 2 to 4 stay as they are, so forks written by earlier versions remain hidden. The Copilot arguments are unchanged (#53, #57).

## Amendment 2026-12-04: Copilot reports run in a fresh, locked-down session and never resume the user's session (#57)

Copilot report runs no longer resume the user's session. They start a new Copilot session in a dedicated report working directory, `<temp>/ai-session-stats-report`, with the report instruction and a digest of the session on standard input, and delete that session afterwards. This supersedes these statements, which describe the behaviour before this change:

- Prologue (Summary): "Copilot resumes in place", "a Copilot report turn that would pollute the metrics of the original session" and "with the Copilot report turn, and everything until the next real user message, excluded from the original session's tokens, tools, hooks, turns and subagents".
- Discussion (Context): "Copilot resumes in place, so its report turn pollutes the metrics of the original instead."
- Solution (Decision), layer 5: it now applies only to Copilot sessions that were reported before this change. A new report no longer adds a turn to the original session.

New layer 6 (Copilot): the report session runs with the report working directory as its `cwd`, and the index drops every session whose `cwd` equals it (the rule that already hides Evolve's sessions). The exact-prompt rule (layer 2) cannot identify the new report session, because its first message is the instruction plus the digest, so layer 6 is what hides it when the backend could not delete it (cancelled or timed-out run, or a failed delete).

Security constraints:

- Arguments. The command line has 21 arguments: 19 constants, `--session-id`, and a GUID the backend generates. The 19 constants are the lockdown that Evolve also uses, kept in one shared place for Evolve and for reports, together with the environment variables removed from the child. Nothing derived from the session goes into the command line, because on Windows the npm `copilot.cmd` shim has `cmd.exe` parse the command line again.
- Standard input. It holds a constant instruction, a blank line and one JSON line with the digest, and it is pure ASCII: every non-ASCII character and every at sign is written as a JSON unicode escape, which has the same JSON meaning. A raw at sign would make the CLI attach a file, and the CLI folds look-alike characters such as the fullwidth at sign into a real at sign before it parses file references (verified with Copilot CLI 1.0.120), so escaping only the at sign is not enough. A guard refuses the run, before any process starts, if a non-ASCII character or a raw at sign remains. The cap on the digest's prompt text is measured on the escaped size.
- Cleanup. The shared cleanup (ADR-0011) takes a closed choice, Evolve or Report, never a path, and looks up the working folder itself. It deletes only the session folder this run created, and only after the process returned normally.
- Working folder. A report run refuses to start unless its working folder is empty, is not a link and can be listed. The CLI loads repository-level hooks and `.mcp.json` from a trusted working folder (verified; the user's configuration trusts the home folder), so anything planted there would run. The CLI leaves the report folder empty after a run. The same risk exists for Evolve's folder and is tracked in #227.

Consequences:

- The original session's history, context and metrics are no longer touched by a report. Layers 1 to 4 are unchanged.
- The digest holds the user's prompts and the compaction recap but no assistant actions or tool results, so a report on a long session says less about what was done than a resumed one did. The owner checks the quality of a digest-based report on a throwaway session before this change merges.
- User-level hooks, plugins and MCP servers of the user's Copilot configuration still run in the report session: they receive the digest and their context reaches the model. This is accepted for now, because policies already restrict which hooks users can install. Reconsideration is tracked in #220.
- A cancelled or timed-out run, or a failed delete, leaves the report session in the user's Copilot history, with the digest in the CLI's own history files. This is accepted as a known limit; a sweep is tracked in #201.
- The CLI's own session index and logs keep residue that the backend cannot clean.

## Amendment 2026-12-25: Claude report runs load only the user's own settings (#265)

A Claude report run is headless and runs in the session's own project folder, because `--resume` looks the session up there. It needs none of that project's configuration, so it now passes `--setting-sources user`. The repository's `.claude/settings.json` and `.claude/settings.local.json`, and its `CLAUDE.md`, are no longer loaded for the run. The user's own settings and managed settings still apply. Evolve's Claude run, which already runs in its own empty folder, is unchanged.

Checked with Claude Code 2.1.358 against a local stand-in for the API, on throwaway sessions: resume and fork still work, the original session file is unchanged and no new session file is written.

Consequences:

- A value that is set only in a project's settings, such as an `env` entry, no longer applies to the report run. A user whose access to the model is configured only there gets a report run that uses their own configuration instead, or fails.
- What the CLI already recorded in the session, including instructions it loaded then and the model it used, still applies to the resumed run.

## Amendment 2026-12-31: Fewer Copilot report sessions stay behind (#925)

The amendment of 2026-12-04 accepted that a cancelled or timed-out run, or a failed delete, leaves the report session in the user's Copilot history. That limit is now smaller: after a cancel or a timeout the session is deleted once the end of the process is confirmed (ADR-0011, amendment of 2026-12-31). When it could not be confirmed as deleted, the session's report card says so and names the report version.

What remains is a session whose run was cut off by a stop of the app, whose process did not end in time, or that could not be deleted, and the sessions that earlier versions left behind. Removing those is #201.
