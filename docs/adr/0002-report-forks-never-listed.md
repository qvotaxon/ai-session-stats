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
