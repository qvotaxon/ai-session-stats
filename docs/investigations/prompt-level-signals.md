# Investigation: prompt-level signals in Claude Code and Copilot CLI transcripts

- Status: Findings recorded, with open gaps listed under "What could not be determined"
- Date: 2026-12-11
- Updated: 2026-12-12 (#418): two more owner-run Copilot CLI sessions (1.0.124 and 1.0.125) added, covering a plan rejection, the `interactive` plan choice and permission facts. See "Two further owner-run Copilot sessions (2026-12-12)".
- Updated: 2026-12-12 (#424): a third owner-run Copilot CLI session (1.0.125) added; it shows a cancelled `ask_user` question form, a second `exit_only` answer and a `recommendedAction` of `interactive`, and corrects statements and counts above. See "Third owner-run Copilot session (2026-12-12)".
- Issue: qvotaxon/ai-session-stats#249
- Epic: qvotaxon/ai-session-stats#247
- Builds on: `docs/investigations/ai-usage-data-inventory.md` (#66)
- Feeds: #254 (per-prompt timeline), #256 (live per-session state), #408
- Scope: read-only investigation. No product code is changed and nothing is implemented here.

## Goal

The developer-insights epic analyses sessions per prompt: the context size at
each prompt, how long the agent worked, how long it was blocked, how long the
user took to reply, and events such as corrections, clarifying questions,
interruptions and compactions. This document records, per CLI, which of those
signals the local session files carry, how to find them, and which are not
available. It answers the six questions of #249.

## Method, versions and limits

Everything below was measured on the author's own session files, on one
machine, by a throw-away script that printed only field names, enumerated
values, counts and time differences. No prompt, response or tool text is
quoted, and the sample lines further down are synthetic.

| Item | Value |
| --- | --- |
| Claude Code transcripts, first pass | 160 main transcripts and 1,691 subagent transcripts (1,851 files in all), about 246,000 lines. Unless a count says otherwise, counts come from this pass. |
| Claude Code transcripts, recount | A second pass (after the interactive sessions below were added) covered 163 main and 1,697 subagent files (1,860). It was used for the prompt-chain, ordering and `permissionDecision` counts, which say so. The lines span 2026-10-28 to 2026-12-11. |
| Claude Code versions seen in the `version` field | 2.1.302, 2.1.322, 2.1.332, 2.1.334, 2.1.335. The CLI installed for the live checks reported 2.1.334. Version 2.1.335 is in the history (one main transcript, 449 conversation lines) although it is newer than the installed CLI; why was not determined. |
| Copilot CLI session state | 101 sessions (`events.jsonl`), about 189,000 events, from the first pass; the interactive sessions below are separate. A later structure-only count on 2026-12-12 found 105 session folders with an `events.jsonl` (130 folders in the store); a second count the same day, after the third interactive session below, found 106 (131 folders). Copilot counts marked "later count" come from the first 2026-12-12 pass (105 of 130 folders); counts marked "second count" come from the second pass (106 of 131); all other Copilot counts are first-pass. (Claude counts marked "later" are separate recounts of the Claude files.) |
| Copilot CLI versions seen in `session.start` | 1.0.92 to 1.0.121 in the 101-session history, including `unstable` builds and `0.0.0`; the first interactive session records 1.0.121 and the second records 1.0.124. The installed CLI reported 1.0.121 at the first pass and 1.0.124 later. Two further interactive sessions on 2026-12-12 record 1.0.124 and 1.0.125, so the whole range seen is now 1.0.92 to 1.0.125. |
| Headless live runs | Three short `claude -p` runs in an empty throw-away repository (plan mode, `ExitPlanMode`, `/compact`). Their transcripts were read for structure only. |
| Interactive live sessions | One Claude Code session (2.1.334) and two Copilot CLI sessions (`session.start` 1.0.121 and 1.0.124), run by the owner in a throw-away repository with invented prompts, to cover plan approval, plan rejection (Claude Code) or exit without running the plan (Copilot CLI), and manual compaction. No Copilot plan rejection was observed in these two. Two further Copilot CLI sessions on 2026-12-12 (`session.start` 1.0.124 and 1.0.125, throw-away repository, invented prompts) did show a plan rejection ("Suggest changes") and the `interactive` choice. A third Copilot CLI session on 2026-12-12 (`session.start` 1.0.125, same conditions) showed a cancelled question form and a second `exit_only` answer. Described in "Owner-run interactive sessions", "Two further owner-run Copilot sessions (2026-12-12)" and "Third owner-run Copilot session (2026-12-12)" below. |

Limits that apply to every answer:

- **The "indexed history" is only what is still on disk.** The oldest Claude
  version found is 2.1.302, and the oldest conversation line is dated
  2026-10-28 (44 days before the run). The cause of the cut-off is not
  verified. `cleanupPeriodDays` is not set in the local settings, so the 30-day
  default from #66 would apply; the oldest main transcript file was last
  modified 2026-11-12, which fits a cleanup by last-modified time, but that was
  not confirmed (a long-running session can hold lines older than 30 days).
  The 2.0.77 format described in #66 could not be re-tested, and nothing here
  claims that it behaves like 2.1.x.
- **One user, one machine.** Counts show what occurs, not how often it occurs
  for other people. Plan mode and manual compaction do not occur in the
  six-week history; they are covered by the interactive sessions only.
- **Both formats are internal.** Neither CLI documents its on-disk schema, so
  every field below is observed, not promised.

## Claude Code

### Line types that matter

A transcript is JSONL. Every conversation line has `uuid`, `parentUuid`,
`timestamp`, `sessionId`, `version`, `isSidechain`, `cwd`, `gitBranch`,
`entrypoint`. Other line types (`file-history-snapshot`, `api-request`,
`api-request-blob`, `queue-operation`, `last-prompt`, `cost-state`, ...) are
bookkeeping and mostly carry no `uuid` and sometimes no `timestamp`.

| `type` | Used for | Key fields |
| --- | --- | --- |
| `user` | human prompts, tool results, meta rows, compaction summaries, interrupts | `message.content` (string or block array), `origin`, `promptSource`, `promptId`, `isMeta`, `isCompactSummary`, `interruptedMessageId`, `toolUseResult`, `permissionDecision`, `sentAtMs` |
| `assistant` | one line per content block of an API response | `message.id`, `message.usage`, `message.content[]`, `requestId`, `requestRef`, `apiBlockIndex`, `isAbortedMidStream` |
| `system` | `turn_duration`, `compact_boundary`, `stop_hook_summary`, `away_summary` | `durationMs`, `messageCount`, `compactMetadata` |
| `attachment` | hook results, `plan_mode`, `plan_mode_exit`, `queued_command` | `attachment.type` and type-specific keys |
| `api-request` | request sent to the API | `id`, `timestamp`, `params` |
| `queue-operation` | prompts typed while the agent works | `operation` (`enqueue`, `dequeue`, `remove`, `popAll`), `reason` |

### Q1. Where does a user prompt start, and which request gives its context size?

**The prompt line.** A line is a human prompt when all of these hold:

1. `type == "user"` and `isSidechain == false` (the main file, not a subagent).
2. `message.content` has no `tool_result` block.
3. `isMeta` and `isCompactSummary` are not true.
4. The content is not an interrupt marker (see Q2).
5. `origin.kind == "human"`, **or** `promptSource == "sdk"` with no `origin`
   (headless runs: 7 rows in the first pass, 10 in the recount). Rows with any
   other `origin.kind` (`peer`, `task-notification`) are not human prompts.

Evidence for the `origin` rule, first pass, over the 160 main transcripts
(counts are lines; the rows for prompts, in the first three lines, add up to
2,980 + 72 + 49 + 7 = 3,108 prompt rows):

| Kind of `user` line | `origin.kind` | `promptSource` | Lines |
| --- | --- | --- | --- |
| Typed prompt | `human` | `typed` | 2,980 |
| Prompt typed while the agent was busy | `human` | `queued` | 72 |
| Prompt from a headless run | `human` (49) or absent (7) | `sdk` | 49 + 7 |
| Message from another agent | `peer` | `system` | 2,073 (all `isMeta`) |
| Background task finished | `task-notification` | `system` | 1,251 |
| Compaction summary | absent | absent | 68 |
| Interrupt marker | absent | absent | 52 |
| Slash-command wrapper | absent (4 lines have `human`) | absent | 126 |

`origin.kind` also exists as the shorter `turnOrigin` (`human`, `peer`,
`task_notification`, `sdk`) on 5,390 lines. `turnPosition` holds
`{promptIndex, turnIndex}` on 5,434 lines. These are an alternative to the
rules above and were not tested further. `promptId` is on nearly every user
line, tool results included, and groups all lines that belong to one prompt.

Ambiguities that need a decision when this is implemented:

- A slash command (`/clear`, `/model`, ...) is stored as a string that starts
  with a `<command-...>` tag, almost always without `origin`. It is a human
  action but not a prompt to the model, so it should not count as a prompt.
- A prompt with `promptSource == "queued"` was typed while a turn ran. Its
  `queue-operation` `enqueue` row carries the time the user pressed enter; the
  `user` row carries the time it was delivered. If the queue row has
  `reason == "absorbed_mid_turn"` (1,751 rows) the prompt was merged into the
  running turn instead of starting a new one.
- From 2.1.332 a prompt row also carries `sentAtMs` (client send time, 1,542
  rows) and `turnPromptId`. Older rows have neither.

**The first request after the prompt.** An API response is written as one
`assistant` line per content block (`thinking`, `text`, `tool_use`), all
sharing `message.id` and `requestId`.

- The first request of a prompt is the first `assistant` line that follows the
  prompt line in the same `parentUuid` chain. Walking `parentUuid` from the
  first following main-file `assistant` line back to the prompt line succeeded
  for 3,060 of 3,128 human prompts (97.8%) in the recount. Those 3,128 are
  3,118 prompt rows with `origin.kind == "human"` plus 10 headless rows with
  `promptSource == "sdk"` and no `origin`; the table above counts fewer because
  it is from the first pass. The other 68 prompts have a broken chain (not
  investigated further), so a reader must fall back to "next assistant line in
  time order" and count the fallbacks. (A first-pass walk that included
  task-notification rows gave 4,233 of 4,327; do not compare it with this.)
- The context size of that request is
  `usage.input_tokens + usage.cache_read_input_tokens + usage.cache_creation_input_tokens`.
  These three fields were identical on every block line of the same `message.id`
  in all 11,086 messages checked, so any block line of the message gives the
  same context size. `output_tokens` does vary between block lines (streaming),
  as #66 already states.
- Skip `<synthetic>` models and `isApiErrorMessage` lines, as the reader does.
- A matching `api-request` line exists: `assistant.requestRef == api-request.id`
  held for 20,332 of 21,377 assistant lines (95.1%). The `api-request`
  `timestamp` is when the request was sent. The difference to the first
  assistant line was a median of 3.6 s and a 90th percentile of 10.7 s
  (2,987 of the 3,128 human prompts have a matching `api-request` row), so it
  can serve as a time-to-first-response measure.
- Time from the human prompt line to the first assistant line has a median of
  3.8 s and a 90th percentile of 11.8 s (3,128 prompts). A first-pass figure of
  229 s at the 90th percentile and about 13 days at the maximum came from also
  counting task-notification rows and was wrong for human prompts; use the
  human-prompt filter above.

### Q2. How are compaction, interruption, `AskUserQuestion` and plan mode recorded?

**Compaction (observed; automatic in the history, manual in one interactive
session).** In the first-pass history 74 compactions occurred (68 in main
transcripts, 6 in subagents). Each is the sequence `system` row with
`subtype == "compact_boundary"`, then a `user` row with `isCompactSummary ==
true` and `isVisibleInTranscriptOnly == true`, then fresh `attachment` rows.
The `compact_boundary` row carries `compactMetadata` with `trigger`,
`preTokens`, `postTokens`, `durationMs`, `cumulativeDroppedTokens` and, in
most rows, `preservedSegment` and `preservedMessages`. All 74 history
compactions have `trigger == "auto"`. A headless attempt
(`claude -p --continue "/compact"`) wrote no `compact_boundary` row; the text
was treated as an ordinary prompt. In the interactive session a manual
`/compact` did write one: `trigger == "manual"`, with the same sequence
(slash-command wrapper row, `compact_boundary`, `isCompactSummary` row), see
"Owner-run interactive sessions". So `trigger` separates automatic from manual
compaction in 2.1.334. Compaction was not seen on the newest version in the
history (2.1.335; its single transcript has 449 conversation lines and none).

**User interruption (observed).** An interrupt is a `user` row whose content is
a text block starting with a fixed CLI marker, `[Request interrupted by user]`
(43 rows) or `[Request interrupted by user for tool use]` (9 rows). It has no
`origin`. `interruptedMessageId` is set on 45 of the 52 interrupt rows in main
transcripts (2.1.302: 32 of 33, 2.1.334: 13 of 17, 2.1.335: 0 of 2), so it is
not on every interrupt row and was absent on both interrupt rows of the newest
version; the marker text is the reliable test, the id is an extra link. `isAbortedMidStream` on an
`assistant` row (16 rows) is a second, rarer signal. For `Bash` results,
`toolUseResult.interrupted` was `false` on all 25,160 results, so it does not
mark an interruption.

**`AskUserQuestion` (observed).** An `assistant` row with a `tool_use` block named
`AskUserQuestion` (input key `questions`; 12 calls in main transcripts). The
answer is the matching `tool_result`: 10 have `toolUseResult` with
`questions`, `answers`, `annotations`, and 2 have `is_error == true`. 11 of the 12
results carry a `permissionDecision`. The time between the `tool_use` row and
the `tool_result` row is the time the user took to answer: median 269 s,
90th percentile 703 s (12 calls). A clarifying question asked as plain
assistant text, without the tool, has no marker and cannot be detected from
structure.

**Plan mode (headless non-approval, then interactive approval and rejection).**
The six-week history contains no plan-mode use at all (no `plan_mode`
attachment, no `ExitPlanMode` call, no `permissionMode` other than `auto`). It
was first tested with two headless `claude -p --permission-mode plan` runs,
which only show a **non-approval** (nobody can answer in `-p`), not a user
rejection. What those runs recorded:

- The prompt `user` row has `permissionMode == "plan"`.
- An `attachment` row with `attachment.type == "plan_mode"` (keys
  `reminderType`, `isSubAgent`, `planFilePath`, `planExists`) marks the plan
  mode period.
- `ExitPlanMode` appears as an ordinary `tool_use` block. In the headless run
  it was not approved: the `tool_result` has `is_error == true`, a string
  `toolUseResult` and **no** `permissionDecision`.
- The next prompt carries an `attachment` of type `plan_mode_exit` (keys
  `planFilePath`, `planExists`) and its `permissionMode` is back to the normal
  mode.

**Interactive approval and rejection.** The owner-run session (below) shows
both, and they are distinguishable on the `ExitPlanMode` `tool_result` row:

| | `permissionDecision` | `is_error` | `toolUseResult` | Follow-up row |
| --- | --- | --- | --- | --- |
| Approved | `accept`, `source: user_temporary`, `grantScope: session` | false | object with `plan`, `isAgent`, `filePath` | `plan_mode_exit` attachment, then an `auto_mode` attachment on the first approval |
| Rejected | `reject`, `source: user_reject` | true | string | the model carries on in plan mode |
| Headless non-approval | absent | true | string | `plan_mode_exit` on the next prompt |

So a rejection and a headless non-approval share `is_error` and the string
result; only the presence of `permissionDecision` with `user_reject` says a
human rejected. This is one session, so the shapes are observed, not proven
stable.

### Q3. Subagent transcripts: timestamps, ordering and the link to the starting tool call

- **Timestamps are present on every conversation line** (`user`, `assistant`,
  `attachment`, `system`). The 35,795 subagent lines without one are the 35,787
  `api-request-blob` lines and 8 `fork-context-ref` lines.
- **Order is not guaranteed.** In the recount (conversation lines only),
  866 of 1,697 subagent files and 158 of 163 main files contain at least one
  line with a timestamp earlier than a line before it (1,024 of 1,860 files).
  In the first pass, over all 1,851 files, the backwards steps were mostly
  `attachment` rows (1,477 cases), then `assistant` (393) and `user` (162). Half
  of the backwards steps are under 0.4 s, but the 90th percentile is about 46
  minutes, so some are replayed or resumed lines. Read
  lines by `parentUuid`, or sort by `timestamp`, and never rely on file order
  for durations.
- **The link to the starting call.** In the main transcript, the `Agent` tool
  call has an `id`. Its `tool_result` row has `toolUseResult.agentId`, and the
  subagent transcript is `<sessionId>/subagents/agent-<agentId>.jsonl`. This
  resolved for 1,649 of 1,771 results (93.1%). Reasons for the 122 misses were
  not investigated (a missing file is one candidate). Every line in a subagent
  file carries `agentId` and `isSidechain: true`. `attributionAgent` is on
  `assistant` rows only: in a later structure-only count it was on 85,154 of
  85,177 `assistant` rows and on no `user`, `attachment`, `system` or other row,
  and not on the first row of any subagent file. The first
  line is a `user` row with `parentUuid == null` in 1,683 of 1,691 files, and
  the other 8 start with a `fork-context-ref` row (`parentSessionId`,
  `parentLastUuid`, `contextLength`).
- **The link to the prompt.** The first subagent `user` row has a `promptId`
  that equals a `promptId` in the main transcript in 1,680 of 1,683 cases, so a
  subagent can be attributed to the human prompt that caused it, even when the
  `Agent` result is missing.
- Subagent token usage is in the subagent file only; the main transcript has
  `toolUseResult.usage` and `totalTokens` for finished subagents (17 rows
  observed), which is a summary, not a per-request record.

### Q4. Can blocked-on-permission time be separated from tool time?

**Not from the transcript alone.** What exists:

- Nearly every tool result row carries `permissionDecision: { decision, source,
  ... }`: in the recount, 7,164 of 7,204 main-transcript tool-result rows
  (99.4%) and 52,645 of 53,504 subagent rows (98.4%). The 40 main-transcript
  rows without it are all error results (`is_error == true`: `Edit` 15, `Bash`
  13, `Write` 4, `Skill` 2, and one each for `Agent`, `AskUserQuestion`,
  `ExitPlanMode`, `Monitor`, `Read` and an MCP tool), which fits a call that was
  refused or failed before a decision was recorded; that reading was not
  verified. The `source` values on the 7,164 rows: `config` (6,959),
  `user_temporary` (185), `hook` (18), `user_reject` (2), which add up.
  `source == "user_temporary"` or `"user_reject"`
  means a human was asked, so the *fact* of a prompt is recorded. Extra keys:
  `reasonType` (`classifier`, `mode`, `other`, `hook`, `rule`,
  `subcommandResults`), `grantScope` (`once`, and `session` on the interactive
  plan approvals), `reasonCode`. A later structure-only look (after the recounts,
  so its counts are not in them) also found `ruleSource` (45 rows),
  `classifierCategory` (41) and `circuitBreaker` (6), all on 2.1.334 rows, and
  `origin.kind == "coordinator"` (444 rows, subagent files only). They may be
  newer than the investigation, their meaning was not examined, and they are not
  part of the version-stability answer below.
- There is no timestamp for "prompt shown" or "answered". The only available
  value is `tool_result.timestamp - tool_use.timestamp`, which holds waiting
  time plus execution time together. Measured in the first pass on `Bash` calls: median 1.8 s when
  `source == "config"`, median 31 s when `source == "user_temporary"` (129
  calls). For other tools: 0.2 s against 132 s (53 calls).
- Execution time is not recorded separately. `toolUseResult.durationMs` exists
  only for `Glob` (98 results). `cost-state` rows hold session totals
  (`totalToolDuration`, `totalAPIDuration`) with no per-call value.
- No hook attachment for a permission request exists in the history. Hook
  attachments carry `hookEvent` values `SessionStart`, `Stop`, `PreToolUse` and
  `PostToolUse` only.

So an upper bound for the blocked time of a human-approved call is available
(the whole difference), but a split is not.

**Which source would give it.** #78 names two candidates, taken from the
Claude documentation and not tested here:

- A `PermissionRequest` hook fires when a prompt is about to show (per #78), so
  it would give the **start** of the wait. It sees the request, not the answer,
  so it cannot give the end.
- The OpenTelemetry `tool_decision` event carries the decision (accept or
  reject) and its `source`. If its timestamp is the moment the decision was
  made, it would give the **end** of the wait; together with the hook that
  bounds the blocked time. Whether the event is stamped at decision time was
  not checked, so this is a reasoned candidate only, not a known fact.

Neither source is in the transcript, and no hook attachment for a permission
request exists in the history. Choosing between them belongs to #78.

### Q6 (Claude). Stability across the versions seen

Observed over 2.1.302 to 2.1.335 (44 days, so a narrow window). Version
samples differ a lot in size. File counts per version are main transcripts
that hold at least one conversation line with that `version`: 163 main files
give 168 file-version pairs because 5 files hold lines of both 2.1.302 and
2.1.334 (a session that continued across a CLI upgrade) and are counted under
both. 2.1.302 has 34,779 conversation lines in 115
files and 2.1.334 has 24,136 in 50 files, but 2.1.322 has 29 lines in 1 file,
2.1.332 has 98 in 1 file and 2.1.335 has 449 in 1 file. A signal "seen in every
version" in the small three is weak evidence. These are recount figures.

| Signal | Stable across all 5 versions | Note |
| --- | --- | --- |
| `origin.kind`, `promptSource`, `promptId`, `turnOrigin`, `turnPosition` | yes | present in every version, including the three small samples |
| `permissionDecision` on tool results | yes, where a decision exists | on 99% or more of tool-result rows per version (2.1.302: 4,343 of 4,365; 2.1.334: 2,732 of 2,750; 2.1.322: 2 of 2; 2.1.332: 21 of 21; 2.1.335: 66 of 66); the missing rows are error results |
| `compact_boundary` and `isCompactSummary` | seen in 2.1.302 and 2.1.334 only | none in 2.1.322, 2.1.332 or 2.1.335, including the newest; those samples are small, so "absent" is not shown |
| `interruptedMessageId` | not stable | on 32 of 33 interrupt rows in 2.1.302, 13 of 17 in 2.1.334, 0 of 2 in 2.1.335 (newest); use the marker text |
| `sentAtMs`, `turnPromptId` | no: 2.1.332 and later only | absent in 2.1.302 and 2.1.322 |
| `assistant` usage fields | yes | consistent with #66 |

Needs a version guard: `sentAtMs` / `turnPromptId` (use only when present),
`interruptedMessageId` (use the marker text as the primary test), and anything
else not in the table. A parser must treat an unknown `origin.kind` as "not a
human prompt". The field list in #66 was pinned to 2.0.77; the `origin` family
did not exist as far as #66 recorded (it lists none), so a 2.0.x file has to be
checked before the rule above is applied to it.

## Copilot CLI

Copilot state is `events.jsonl`, one object per line:
`{ type, data, id, parentId, timestamp, agentId? }`. Subagent events are in the
same file and carry a top-level `agentId`. Unlike Claude, `parentId` links
events as a chain (188,757 of 188,840 parents resolve; 83 do not).

### Q5. The same questions for Copilot

**Prompt start.** `user.message` is a human prompt when it has no top-level
`agentId` and no `data.source` (1,232 of 1,597 rows). Other rows have
`source` set to an agent id, `system` or `memory`: 365 rows, which are prompts
sent to subagents or injected context. `data.delivery` says how the prompt
arrived: `idle` (1,169, a normal prompt), `steering` (39, typed while the agent
worked) or `queued` (24); that is 1,169 + 39 + 24 = 1,232, so every human
prompt row has `delivery`. 124 of the 365 non-human rows lack it.

**Context size at a prompt.** Not on the prompt row. The nearest source is the
first `session.usage_record` after the prompt (without `parentToolCallId`):
`data.usage` has `inputTokens`, `outputTokens`, `cacheReadTokens`,
`cacheWriteTokens`, `reasoningTokens`, `apiCallId`, `duration`,
`timeToFirstTokenMs`, `maxPromptTokens`, `initiator`. Caveats:

- `inputTokens >= cacheReadTokens` on all 978 prompts checked, so `inputTokens`
  probably already includes cached tokens. Adding `cacheReadTokens` as for
  Claude would double count. Whether `cacheWriteTokens` is also included was
  not determined.
- 254 of 1,232 prompts had no usage record before the next human prompt. The
  cause was not investigated (aborted or slash-command prompts are candidates).
- `apiCallId` matches an `assistant.message` in 10,554 of 10,797 records
  (97.7%).
- Versions 1.0.94 to 1.0.105 also write `model.model_call_success` with
  `responseUsage.prompt_tokens` and `ttftMs`. These events are absent in later
  versions.
- `session.compaction_start` carries `currentTokens`, `systemTokens`,
  `conversationTokens`, `toolDefinitionsTokens` and `tokenLimit`, and
  `session.shutdown` carries the same set. These give context size at those
  moments only, not at every prompt.

**Agent working time.** Between the prompt and `assistant.turn_end` (no
duration field on the turn itself). `tool.execution_complete` has no duration,
but timestamps give it. `session.shutdown.totalApiDurationMs` is a session total.

**Reply time.** The gap between the last main-agent `assistant.turn_end` and
the next human `user.message`: median 103 s, 90th percentile 1,274 s over 1,143
prompts. Resumes inflate the tail (maximum about 3.8 days).

**Interruption.** An `abort` event with `data.reason` of `user_initiated` (45)
or `user_abort` (32). The difference between the two reasons was not
determined.

**Compaction.** `session.compaction_start` (1,579) and
`session.compaction_complete` (1,576). The only `trigger` observed is
`threshold` in the 101-session history. The complete event has
`preCompactionTokens`, `postCompactionTokens`, `tokensRemoved`, `success`,
`summaryContent` and, from newer versions, `outcome` (`applied` 619,
`cancelled` 4). In the owner-run interactive session a manual `/compact` wrote
`trigger == "manual"` on both events, so the same `trigger` field separates
manual from automatic compaction.

**Clarifying questions.** The `ask_user` tool (239 calls). Its answer is a
`human_response.recorded` event (`requestId`, `toolCallId`, `actor`,
`response`; 158 events, `actor` always `human_response`; a cancelled form is
recorded the same way, see below), and the time to answer
is `tool.execution_start` to `tool.execution_complete` of that call: median
79 s, 90th percentile 586 s. Of 239 calls only 158 have a recorded human
response; the other 81 were not explained. A second structure-only count
(2026-12-12) shows they cluster on the old `question` shapes and on unstable
builds (details in the #254 section below).

The call has two argument shapes. A later structure-only count (first
2026-12-12 pass, 240 calls over 105 sessions) found 194 calls with the keys `message` and
`requestedSchema` (an elicitation form), on 1.0.94 to 1.0.124 builds, and 46
older calls on a `1.0.92`
`unstable` build and on `0.0.0` builds: 45 with `question` and `choices` and 1
with `question` only. The form's `requestedSchema` is an object with a
`properties` map; a property has `type` and `title`, and a chosen-from-a-list
property also has an `enum` and a `default`. The answer's `human_response.recorded`
`response` then has `responseKind == "ask_user"`, `content` (an object keyed by
the schema's property names), `message` and `requestedSchema`. A free-typed
answer to the enum property is not stored in a separate field: it lands in the
same `content` key as a chosen value and can only be told apart because it is
outside that property's `enum` (observed once, in one 1.0.124 session; both
that and the shape split are structure counts, not a claim about how often it
happens). In that session, `ask_user` start to `human_response.recorded` took
44.2 s.

A second count the same day (241 calls over 106 sessions) adds one call from the
third interactive session, so there are 195 calls with `message` and
`requestedSchema`, on 1.0.94 to 1.0.125 builds; the 46 older calls are
unchanged, and so is the number of calls without a matched
`human_response.recorded` (83, see the #254 section; 160 `ask_user` responses
exist, of which 158 match an `ask_user` start and 2 do not, which was not
examined). **A cancelled form:** that new call was cancelled (the owner
reports pressing Esc on the form, before any plan existed; the file records
only `action` `cancel`). It is recorded as a `human_response.recorded`
whose `response` has `responseKind == "ask_user"`, `content` as an empty object,
`message`, `requestedSchema` and an extra key `action` with the value `cancel`,
followed by `tool.execution_complete` with `success == true`. There is no
`abort`, no mode change and no second call, and the call took 2.4 s from start
to response. The `action` key occurs in no other `ask_user` response in the
store (1 of 160). Whether an ordinary answer on 1.0.125 also writes `action`
(for example `accept`) is unknown: no answered `ask_user` exists on 1.0.125.
This is one call in one session.

**Plan mode.** The 101-session history has none: there is no plan-related tool
among its 20,906 tool starts and `user.message.data.agentMode` is only ever
`interactive` (46 rows). The Copilot CLI versions of the five owner-run sessions
(`session.start` 1.0.121 and 1.0.124 on 2026-12-11, 1.0.124, 1.0.125 and 1.0.125
on 2026-12-12) do have a plan mode, and the sessions
record it (below): `session.mode_changed`
events (`previousMode`, `newMode` of `interactive`, `plan` or `autopilot`),
`user.message` with `agentMode == "plan"`, an `exit_plan_mode` tool call, and a
`human_response.recorded` event whose `response` has `responseKind ==
"exit_plan_mode"`, `approved`, and, per answer, `selectedAction` and
`autoApproveEdits` or `feedback` (see the table). The five sessions hold six
such responses, all with the same `actions` list; `recommendedAction` was
`autopilot` in five and `interactive` in one (see below).

| Answer (as the owner reported it, where known) | `approved` | `selectedAction` | `autoApproveEdits` | Other keys | Mode change | Sessions |
| --- | --- | --- | --- | --- | --- | --- |
| Approve and run (autopilot) | `true` | `autopilot` | `true` | | `plan` to `autopilot` | 2 (1.0.121, 1.0.124) |
| Exit without running | `true` | `exit_only` | `false` | | `plan` to `interactive` | 2 (1.0.124, 1.0.125) |
| Interactive | `true` | `interactive` | `false` | | `plan` to `interactive` | 1 (1.0.125) |
| Suggest changes (plan rejected) | `false` | absent | absent | `feedback` (a string; its text is never quoted here) | none | 1 (1.0.125) |

- `selectedAction` is the field that says which way an approved plan review was
  answered. In all six responses the `actions` list was `autopilot`,
  `interactive`, `exit_only`. `recommendedAction` was `autopilot` in five
  (1.0.121, 1.0.124 twice, 1.0.125 twice) and `interactive` in one (the third
  1.0.125 session, a call that was then answered `exit_only`); it is the same
  in the call arguments and in the response each time. Nothing structural
  explains the difference (same model, `agentMode` plan, same `actions` list,
  same argument keys, no permission request before any call), so it is
  probably the model's choice, since it is an argument the model writes into the
  call (an inference). The owner reports that the menu puts the recommended entry first, so
  never read a position: key on `selectedAction`. Observed
  values: `autopilot` (plan approved, mode changes `plan` to `autopilot`,
  `autoApproveEdits: true`, the agent then executes the plan), `exit_only`
  (mode changes `plan` to `interactive`, `autoApproveEdits: false`, the agent
  does not execute the plan; seen in two sessions, and in both the tool result
  text contains `exit_only`, which confirms the value) and `interactive` (mode changes `plan` to
  `interactive`, `autoApproveEdits: false`; seen once, on 1.0.125, so it is
  an observation on one session, not a general rule). That `exit_only` is
  option 3 of the review is an inference (see "What could not be determined").
- **`approved` is `true` for `exit_only` and `interactive` too**, so it does not
  tell an exit from an approval to run. Use `selectedAction` for that.
- **A rejected plan** ("Suggest changes", as the owner reported the choice) is
  recorded as an `exit_plan_mode` response with `approved == false` and a
  `feedback` key, **without** `selectedAction` and **without**
  `autoApproveEdits`. No `session.mode_changed` follows (the mode stays
  `plan`), and the tool call still completes with `success == true`, so a
  rejection is not an error result, unlike Claude's `user_reject`. The feedback
  string was non-empty. This comes from **one session** on 1.0.125; the key set
  of a rejection on other versions is not verified (see "What could not be
  determined").
- Time to answer is `exit_plan_mode` start to `human_response.recorded`:
  10.4 s (approval, first session), 581 s (exit without running, second
  session), 46.05 s (rejection) and 26.05 s (`interactive` answer) in the
  1.0.125 session, and 179.3 s (autopilot) in the 1.0.124 session of
  2026-12-12, and 16.5 s (`exit_only`) in the third session; all timestamps
  are taken from the file. The 179.3 s is not a
  decision time: see the next section.

**Subagents.** `subagent.started.data.toolCallId` equals a
`tool.execution_start.data.toolCallId` for all 342 subagents. Child events have
a top-level `agentId` that is not the tool call id and not any other id found;
they reach the parent through `parentId == subagent.started.id` (317) or
`data.parentToolCallId` (25). `subagent.completed` has `durationMs`,
`totalTokens`, `totalToolCalls`. Per-request tokens of a subagent are in its
own `session.usage_record` events (marked with `parentToolCallId`).

**Timestamps.** Present on every event. 93 of 101 sessions are in order; the
8 others step back by at most 10.3 s. This is far better than Claude, and
ordering by file position is acceptable for Copilot, with a tolerance.

### Q4 (Copilot). Blocked time on a permission prompt

**Yes, from the file alone.** `permission.requested` and `permission.completed`
share a `requestId`, and `permission.completed.data.decisionSource` says who
decided:

| `decisionSource` | Events | Median request to completion | 90th percentile |
| --- | --- | --- | --- |
| `host_policy` (no human) | 130 | 0.007 s | 0.04 s |
| `human_response` | 99 | 8.6 s | 143 s |
| `unattended_fallback` | 2 | 0.01 s | 0.01 s |
| absent | 8 | 7.4 s | 30.6 s |

Requests have `data.permissionRequest.kind` (`read`, `shell`, `mcp`, `write`,
`url`, `hook`) and `data.permissionMode` (`manual`, `allow-all`).
`permission.completed.data.result.kind` includes `approved`,
`approved-for-location`, `denied-interactively-by-user`, `cancelled`. Tool
execution time is separate (`tool.execution_start` to `_complete`), so blocked
time and execution time can be told apart.

A later structure-only count (first 2026-12-12 pass, 105 sessions) found more values and
corrects the reading of the rows without `decisionSource`:

- `decisionSource == "unattended_fallback"` is on 4 completions now (the table
  above has the 2 of the first pass). Three have `result.kind ==
  "denied-no-approval-rule-and-could-not-request-from-user"` (two on 1.0.124,
  one on 1.0.117) and the tool call that follows ends with `success == false`
  and `error.code == "denied"` (a human refusal records `rejected`, see the
  first interactive session). The fourth (1.0.103-unstable) has `result.kind ==
  "denied-interactively-by-user"` with the same source and also a `denied`
  error code; that one is still unexplained. So the kind that was
  not explained before is explained for the 1.0.117 row (same kind, source and
  code, although that request was made in `interactive` mode) but not for the
  1.0.103-unstable row.
- In the one 2026-12-12 autopilot session (`permissionMode == "manual"`; the
  "Enable autopilot mode" submenu entry chosen is not recorded) two requests
  that would prompt were denied without a prompt: each was completed 0.002 s
  after it was requested, with `unattended_fallback`. The same source also
  denied without a prompt outside autopilot: the 1.0.117 row (0.003 s) and the
  1.0.103-unstable row (0.012 s, which is where the 0.01 s in the table comes
  from) were both in `agentMode == "interactive"` with `permissionMode ==
  "manual"`. So a fast denial depends on neither mode alone. Whether other
  autopilot submenu entries behave the same was not observed.
- **A missing `decisionSource` is not always an older format.** After an
  `abort` the open request is completed with `result.kind == "cancelled"`,
  `result.reason == "Session aborted"` and **no** `decisionSource`. Three such
  rows exist: two on 1.0.97 and one on 1.0.125. Two of them (one on 1.0.97, the
  one on 1.0.125) have an `abort` event with `reason == "user_initiated"`
  between request and completion; the third, on 1.0.97, has no `abort` event in
  between (cause not determined). The tool start belonging to the aborted
  request never completes: the one open `create` call in the 1.0.125 session
  is exactly that. An open `tool.execution_start` after an `abort` is a call
  that was cut off, **not** a call that is waiting, and must not be read as
  waiting. The other 6 completions without `decisionSource` are `approved` on
  `0.0.0` builds, where `permissionMode` is also absent on the request; only
  those 6 still fit an older or different format. All 9 rows should be treated
  as unknown by `decisionSource`, and told apart by `result.kind`.
- In the `abort` case the request-to-completion time is the time until the
  user pressed the abort key (2.3 s in the 1.0.125 session), not a decision
  time.

### Q6 (Copilot). Stability across the versions seen

Field presence changes a lot between 1.0.92 and 1.0.121 in the 101-session history (the interactive sessions add 1.0.124 and 1.0.125, so the whole range seen is 1.0.92 to 1.0.125):

| Signal | Versions where it was seen |
| --- | --- |
| `permission.requested` / `permission.completed` | 21 sessions over the whole range |
| `session.compaction_start`, `abort` | whole range; `outcome` on compaction only in newer builds |
| `model.*` events with `ttftMs` and `responseUsage` | 1.0.94 to 1.0.105 only |
| `external_tool.*` | up to 1.0.108 |
| `data.delivery` on `user.message` | present on all 1,232 human prompt rows; absent on 124 of the 365 non-human rows |
| `decisionSource` | absent on 8 of 239 completions (first pass); 9 of 243 in a later count (first 2026-12-12 pass), 3 of them `cancelled` after an abort (see Q4), 6 `approved` on `0.0.0` builds |
| `ask_user` arguments | `question` + `choices` (and once `question` only) on a 1.0.92 `unstable` build and `0.0.0` builds; `message` + `requestedSchema` from 1.0.94 to 1.0.125 (second count, 2026-12-12) |
| `exit_plan_mode` response | seen on 1.0.121, 1.0.124 and 1.0.125 only; the key set per answer is in the Plan mode table and rests on 1 to 2 sessions per row; `recommendedAction` varies (`autopilot` 5, `interactive` 1) |
| `ask_user` response `action` key | one response on 1.0.125 (`cancel`); none in the other 159 `ask_user` responses (second count, 2026-12-12) |

Needs a version guard: all of the above. The `usage_record` event is the most
consistent token source (10,797 events across the range).

## Owner-run interactive sessions

To close the gaps the headless runs could not, the owner ran one session per
CLI in a throw-away repository with invented prompts (Claude Code 2.1.334 and
Copilot CLI, 2026-12-11), followed by a second Copilot session to cover the
plan-review options. Two more Copilot sessions on 2026-12-12 are described in
the next section. The owner reported Claude Code 2.1.334 and Copilot CLI
1.0.124. The file of the first Copilot session records `session.start`
1.0.121, and the second records 1.0.124.

**Owner-reported (not read from the files):** in both CLIs, the steps were, in
order: approve a plan, reject a plan, run `/compact`, exit. The owner reported
nothing else, such as a missing command or a notice that appeared.

**Read from the files (structure only; times are the files' UTC times):** one
Claude transcript and two Copilot `events.jsonl` files were found by the
throw-away repository and the start time. Nothing about prompt text was recorded.

Claude Code, in file order:

| Step | Evidence in the file | Time to answer |
| --- | --- | --- |
| Prompt 1 in plan mode | `user` row `permissionMode == "plan"`, `origin.kind == "human"`, `promptSource == "typed"`; `plan_mode` attachment | |
| Plan approved | `ExitPlanMode` `tool_use`; result `accept` / `user_temporary` / `grantScope: session`, `toolUseResult` has `plan`, `isAgent`, `filePath`; then `plan_mode_exit` and `auto_mode` attachments; the model then wrote and ran a command | 9 s |
| Prompt 2 in plan mode | `plan_mode_reentry` then `plan_mode` attachments | |
| Plan rejected | `ExitPlanMode` result `reject` / `user_reject`, `is_error == true`, string `toolUseResult` | 14 s |
| Question after the rejection | `AskUserQuestion` call; result `accept` / `user_temporary` / `once` with `questions`, `answers`, `annotations` | 9 s |
| Plan approved again | a second `ExitPlanMode` call, result `accept` / `user_temporary` / `grantScope: session`, then `plan_mode_exit` | 8 s |
| `/compact` | a `user` row holding the `/compact` slash-command wrapper, a `system` `compact_boundary` row with `trigger == "manual"`, `preTokens` 66,874, `postTokens` 19,170, `durationMs` 12,757, then an `isCompactSummary` row | boundary 13 s after the command row |

Copilot CLI, in file order:

| Step | Evidence in the file | Time |
| --- | --- | --- |
| Switch to plan mode | `session.mode_changed` `interactive` to `plan`; `session.mode_notice_delivered`; `user.message` with `agentMode == "plan"`, `delivery == "idle"` | |
| Plan approved | `exit_plan_mode` tool call (arguments `summary`, `recommendedAction`); 10.4 s after the call started, `human_response.recorded` (`responseKind: exit_plan_mode`, `approved: true`, `selectedAction: autopilot`, `autoApproveEdits: true`) and `session.mode_changed` `plan` to `autopilot`; the run then finished with `session.task_complete` | 10.4 s, from `exit_plan_mode` start to `human_response.recorded` |
| Mode switching | five `session.mode_changed` events within 3.4 s (`interactive`, `plan`, `autopilot`, `interactive`, `plan`) | |
| Prompt 2 in plan mode | `user.message` with `agentMode == "plan"`; no `exit_plan_mode` call follows | |
| Permission refused | `permission.requested` (`kind: shell`, `agentMode: plan`); `permission.completed` `decisionSource: human_response`, `result.kind == "denied-interactively-by-user"`; the tool result has `error.code == "rejected"`; then an `abort` with `reason == "user_initiated"` | 2 s |
| `/compact` | `session.compaction_start` and `session.compaction_complete` with `trigger == "manual"`, `outcome == "applied"`, 39,629 to 35,691 tokens; about 10 s apart | 10 s |
| Exit | `session.shutdown`, `shutdownType == "routine"` | |

**Cross-check with the owner-reported order.**

- Claude Code: the file agrees on the order approve, reject, `/compact`, with
  two additions the owner did not mention: a question answered through
  `AskUserQuestion` after the rejection and a **second approval** before
  `/compact`. So the file shows approve, reject, question, approve, compact. I
  cannot tell from structure whether the owner counted the second approval as
  part of the rejection step, or ran an extra one.
- Copilot CLI, first session: the file agrees on approve, then `/compact`,
  then exit. It does **not** show a plan rejection. The only human refusal is
  a **shell permission** request in plan mode, followed by an `abort`; no
  second `exit_plan_mode` call exists. Whether the owner meant that refusal as
  the "reject a plan" step could not be determined.
- Copilot CLI, second session (one prompt in plan mode, one `exit_plan_mode`
  call, then exit): **read** from the file: `selectedAction == "exit_only"`,
  `approved == true`, `autoApproveEdits == false`, mode `plan` to
  `interactive`, the call completed successfully, the agent produced one
  message with no tool call, and the session shut down 18 s later. The owner
  did not report which option was picked; the owner described the options as
  numbered 1 to 4, with option 3 "Exit to Interactive execution mode without
  running the plan". **Inferred:** `exit_only` is option 3, because it is the
  only recorded value that matches "exit without running the plan" and the
  mode went to `interactive` without executing the plan. The mapping from
  option numbers to the `actions` values is not written in the file, so it is
  an inference. Nothing in the file separates "exit without running" from a
  rejection in the user's mind; the file records a successful answer, not an
  error, unlike Claude's `user_reject`.
- Versions: the first Copilot session records `copilotVersion` 1.0.121 in
  `session.start` and the second records 1.0.124, while the owner reported
  1.0.124 for both. Why the first records the earlier version was not
  determined (a session that began before an update is one candidate).

What this does not prove: a single session shows what is recorded, not that it
is recorded the same way every time. Claude plan approval, rejection and manual
compaction each come from one Claude session; Copilot plan mode comes from four
sessions (two of them in the next section) and Copilot manual compaction from
one of them. Whether a Claude plan rejection with
typed feedback differs from one without was not tested.

## Two further owner-run Copilot sessions (2026-12-12)

The owner ran two more interactive Copilot CLI sessions in a throw-away
repository with invented prompts (`session.start` 1.0.124 and 1.0.125), to cover
the plan-review answers the first two did not. The two files were found by
version and start time. Only structure was read: key names, enum values from the
CLI's fixed vocabularies, counts, order and durations. No prompt, answer, plan
text or feedback text was read or is quoted, and `edit-survival-pending.json`
(which holds edit before and after text) was not opened. Times are the files'
own timestamps. Which choice the owner made in each prompt is the owner's
report where it is mentioned; the file shows the recorded values.

**Feedback session (1.0.125), in file order:**

| Step | Evidence in the file | Time |
| --- | --- | --- |
| Plan mode on | `session.mode_changed` `interactive` to `plan`; `user.message` with `agentMode == "plan"`, `delivery == "idle"` | |
| First plan | the agent creates the plan file, and about 3 s later, in the next turn, starts an `exit_plan_mode` call (arguments `summary`, `recommendedAction`) | |
| Plan rejected ("Suggest changes") | `human_response.recorded` with `approved == false` and `feedback`; no `selectedAction`, no `autoApproveEdits`; no `session.mode_changed`; the tool call completes with `success == true` | 46.05 s from call start |
| Agent works again | a new `assistant.turn_start` (same `interactionId`, a new `turnId`) with no new `user.message`; the agent edits the same plan file | 16.7 s from the rejection to the next `exit_plan_mode` call |
| Revised plan | a second `exit_plan_mode` call with its own `toolCallId` and its own `requestId` | |
| `interactive` chosen | `session.mode_changed` `plan` to `interactive` (written 3 ms before the response), then `human_response.recorded` with `approved == true`, `selectedAction == "interactive"`, `autoApproveEdits == false` | 26.05 s from call start |
| Permission asked, then abort | `permission.requested` (`kind: write`, `agentMode: interactive`, `permissionMode: manual`); 2.3 s later an `abort` with `reason == "user_initiated"`, and `permission.completed` with `result.kind == "cancelled"`, `result.reason == "Session aborted"`, no `decisionSource` | 2.3 s |
| Exit | the tool start of the write never completes; `session.shutdown` about 7 s after the abort | |

**Autopilot session (1.0.124), in file order:**

| Step | Evidence in the file | Time |
| --- | --- | --- |
| Plan mode on | `session.mode_changed` `interactive` to `plan`; `user.message` with `agentMode == "plan"` | |
| Question | `ask_user` call with `message` and `requestedSchema`; `human_response.recorded` with `responseKind == "ask_user"`. The answer was typed, so it sits in the enum property's key but outside its `enum` | 44.2 s |
| Plan | the agent creates the plan file and starts the `exit_plan_mode` call 1 ms later, in the same turn | |
| Autopilot approved | `session.mode_changed` `plan` to `autopilot` (written 14 ms before the response), then `human_response.recorded` with `approved == true`, `selectedAction == "autopilot"`, `autoApproveEdits == true` | 179.3 s from call start |
| Writes in autopilot | two `permission.requested` (`kind: write`, `agentMode: autopilot`, `permissionMode: manual`); each completed 0.002 s later with `result.kind == "denied-no-approval-rule-and-could-not-request-from-user"` and `decisionSource == "unattended_fallback"`; each tool call ends `success == false` with `error.code == "denied"` | 0.002 s each |
| End | `session.task_complete` (`success == true`), then `session.shutdown` | |

What these two sessions add (each point rests on these two sessions unless it
says otherwise):

- **A revised plan is linked to the first only by order and context.** The
  second `exit_plan_mode` call has its own `toolCallId` and `requestId` and a
  different `turnId`; the `interactionId` is the same in both turns, and both
  plan versions are in the same plan file (the plan is written once and then
  edited). No field in the second call or in its response points back to the
  first.
- **The autopilot wait is not a decision time.** The 179.3 s covers the whole
  `exit_plan_mode` call. Choosing autopilot is reported to open an
  "Enable autopilot mode" submenu inside the same call; the file shows only one
  long call and then the response. The chosen submenu entry is not recorded as
  such, and no trace of it was observed. Later `permission.requested` events
  carry `permissionMode` and `assistedApprovalAssessment` (keys `status` and
  `reason`), but they hold the same values on the autopilot requests
  (`permissionMode == "manual"`, `status == "not-run"`, `reason == "inactive"`)
  as on the non-autopilot request in the 1.0.125 session, so they say nothing
  about the entry chosen. Whether other submenu entries change these keys is
  untested. The 179.3 s wait is observed; that it is spent in a submenu is the
  owner's report (via the reviewer's profile), not shown in the file, and was
  not re-checked in the CLI code here.
- **`assistant.turn_start.agentMode` stays stale after a mode change.** In both
  sessions every `turn_start` says `plan`, also after `plan` to `interactive`
  and `plan` to `autopilot`, while `permission.requested.agentMode` shows the new
  mode. Read the live mode from the last `session.mode_changed`.
- **In this one autopilot session, permission requests did not wait.** Two
  requests that would prompt were denied in 0.002 s with no prompt
  (`permissionMode == "manual"`; other submenu entries not observed). See Q4
  (Copilot) for the result kind, the interactive-mode fast denials and the abort
  case.
- **After an abort, the request is cancelled and the tool call stays open.**
  `permission.completed` is written with `cancelled` and no `decisionSource`,
  but the tool start of that request never gets a `tool.execution_complete`.

## Third owner-run Copilot session (2026-12-12)

A third interactive Copilot CLI session (`session.start` 1.0.125), in the same
throw-away repository with invented prompts, found as the newest session folder
after the first two of that day. Read for structure only, as above; no prompt,
answer, plan text or feedback text was read (the tool result text was checked
only for the substring `exit_only`), and neither
`edit-survival-pending.json` nor the `input-request-journal` file was opened.
Every number below is a recount from the files, dated 2026-12-12 (a second
structure-only count).

Copilot CLI, in file order:

| Step | Evidence in the file | Time |
| --- | --- | --- |
| Plan mode on | `session.mode_changed` `interactive` to `plan`; `user.message` with `agentMode == "plan"`, `delivery == "idle"`; the agent runs one shell command | |
| Question form cancelled | `ask_user` call with `message` and `requestedSchema` (two properties); `human_response.recorded` with `responseKind == "ask_user"`, `action == "cancel"`, `content` empty; `tool.execution_complete` with `success == true`; no `abort`, no mode change, no second call. The owner reports the Esc was on this form, before any plan existed; the file records only `action == "cancel"` | 2.4 s |
| Agent stops | the agent ends its turn (one message, no tool call) | |
| Idle | no call is open and no event of a call follows; only bookkeeping events | 204.2 s from the last turn end to the next prompt (206.5 s from the response) |
| Second prompt | a new `user.message` (`agentMode == "plan"`, `delivery == "idle"`); the agent runs a shell command, creates the plan file and starts one `exit_plan_mode` call | |
| Exit without running | `session.mode_changed` `plan` to `interactive` (written 17 ms before the response), then `human_response.recorded` with `approved == true`, `selectedAction == "exit_only"`, `autoApproveEdits == false`, no `feedback`; `recommendedAction == "interactive"` in the call arguments and in the response; the tool result is `success == true` and its text contains `exit_only` | 16.5 s from call start |
| End | the agent writes one message; `session.shutdown` with `shutdownType == "routine"` | |

What this session adds:

- **A cancelled question form is a normal response, not an abort.** It has
  `action == "cancel"` and empty `content`, ends the call successfully and
  leaves no open call. The agent then ended its turn, and the session was idle
  until a new typed prompt: a detector must read that period as idle, not as an
  open request.
- **Esc on the plan screen is still not observed.** The owner reports the Esc
  here was on a question form. See "What could not be determined" for the recipe.
- **`recommendedAction` is not always `autopilot`.** Here it was `interactive`,
  in the call arguments and in the response. Across all six recorded
  `exit_plan_mode` calls (1.0.121, 1.0.124 twice, 1.0.125 three times) it was
  `autopilot` five times and `interactive` once. See the Plan mode section for
  the inference that it is the model's choice.
- **`exit_only` now has two sessions** (1.0.124 and this one), both with
  `approved == true`, `autoApproveEdits == false`, mode `plan` to
  `interactive`, no execution, and `exit_only` in the tool result text.
- **Shell tool keys are tool-specific and were not analysed.** `powershell` tool
  events carry `shellToolInfo` on the start event and `shellExecution` and
  `result.structuredContent.shellId` on the completion. They are not new on
  1.0.125: in the store `shellToolInfo` is on `powershell` starts (and on the
  8 `bash` starts of `0.0.0` builds), `shellExecution` on `powershell` and
  `read_powershell` completions (never on `bash`), both from `0.0.0` and
  `1.0.92` unstable builds on; `structuredContent.shellId` is on 1.0.117 and
  1.0.125 only (second count, 2026-12-12; presence only, nothing else about
  them was read). The 1.0.121
  session that ran a shell command has no `shellExecution` and no `shellId`,
  and the 1.0.124 sessions ran none.
- **A second session folder with an `input-request-journal`.** See the #254
  section for the count.

## What this means for #254 (detecting that a session waits for input)

Copilot, from the structure above (a pointer for #254, not a design):

- On builds that write the event, a session waits while an `ask_user` or
  `exit_plan_mode` call has started and its `human_response.recorded` has not
  arrived yet. The window ends at that event, not at `tool.execution_complete`
  (they are a few milliseconds apart). All 6 `exit_plan_mode` calls have the
  event. A second structure-only count (2026-12-12) found 83 of 241 `ask_user`
  starts with no matching `human_response.recorded`, all on the `question` +
  `choices` or `question` shape (`0.0.0` builds 17, a `1.0.92` unstable build
  29) or on unstable builds (`1.0.95` 26, `1.0.103` 10), plus 1 call on 1.0.105.
  81 of the 83 still end with `tool.execution_complete` and `success == true`
  and 2 never complete. So where no event arrives, fall back to
  `tool.execution_complete`, an `abort` or the session end as the end of the
  window.
- A cancelled `ask_user` form (owner-reported Esc, seen once) is recorded
  as a `human_response.recorded` with `action == "cancel"`, so it ends the
  waiting window like an answer does (2.4 s here). The idle period that follows,
  until the next typed prompt (204.2 s here), has no open call and is not a
  request: read it as idle.
- An approval has `selectedAction` (all five approvals seen) and, in all five, a
  mode change. A rejection has `approved == false` plus `feedback` and no mode
  change. Five approvals and one rejection is a small sample. Key on
  `selectedAction`, never on the position of an entry or on `recommendedAction`
  (it was `interactive` once and `autopilot` five times).
- After a rejection the agent works again (16.7 s seen, once) and a new
  `exit_plan_mode` call opens a new waiting window.
- Outside autopilot a request usually waits until `permission.completed`, but
  `unattended_fallback` can deny without a prompt also in interactive mode (2
  rows: 0.003 s and 0.012 s). Treat `permission.completed` as the end and do not
  infer a wait from the mode alone. In the one autopilot session seen, two
  requests were denied in 0.002 s.
- After an `abort`, an open `tool.execution_start` is not a wait: it never
  completes. Treat the `abort` as closing the open windows.
- A newer `input-request-journal` folder exists in 2 of the 131 session folders
  in the store (a second count, 2026-12-12; 106 of the folders hold an
  `events.jsonl`; the first count of the same day found 1 of 130): the 1.0.124
  session and the third (1.0.125) session of 2026-12-12. The files inside were
  not opened because they may hold input text. Both sessions ended normally with
  every call complete, and the third one had a cancelled form, so the folder's
  presence alone does not mean a session is waiting; what the files hold was
  not determined.
- The live mode of a session is the last `session.mode_changed`
  (`assistant.turn_start.agentMode` is stale).

## Field map (abridged, structure only)

Synthetic examples. Values are invented; keys are as observed. `...` marks
removed keys, and no text is present.

Claude, human prompt row:

```json
{"type":"user","uuid":"u-1","parentUuid":null,"timestamp":"2026-01-01T10:00:00.000Z",
 "isSidechain":false,"isMeta":false,"promptId":"p-1","origin":{"kind":"human"},
 "promptSource":"typed","turnOrigin":"human","turnPosition":{"promptIndex":0,"turnIndex":0},
 "message":{"role":"user","content":"<text removed>"},"version":"2.1.334","sentAtMs":1767261600000}
```

Claude, first response block and its usage:

```json
{"type":"assistant","uuid":"a-1","parentUuid":"u-1","timestamp":"2026-01-01T10:00:04.000Z",
 "requestId":"req-1","requestRef":"ar-1","apiBlockIndex":0,
 "message":{"id":"msg-1","model":"model-x","stop_reason":null,"content":[{"type":"thinking"}],
  "usage":{"input_tokens":3,"cache_read_input_tokens":9000,"cache_creation_input_tokens":1200,"output_tokens":20}}}
```

Claude, tool result with a human-approved permission:

```json
{"type":"user","uuid":"u-2","parentUuid":"a-2","timestamp":"2026-01-01T10:02:40.000Z",
 "sourceToolAssistantUUID":"a-2","promptId":"p-1",
 "permissionDecision":{"decision":"accept","source":"user_temporary","grantScope":"once"},
 "message":{"content":[{"type":"tool_result","tool_use_id":"toolu-1","is_error":false}]},
 "toolUseResult":{"...":"removed"}}
```

Claude, compaction and interrupt:

```json
{"type":"system","subtype":"compact_boundary","timestamp":"2026-01-01T10:30:00.000Z",
 "compactMetadata":{"trigger":"auto","preTokens":170000,"postTokens":12000,"durationMs":40000}}
{"type":"user","isCompactSummary":true,"isVisibleInTranscriptOnly":true,"message":{"content":"<text removed>"}}
{"type":"user","interruptedMessageId":"msg-1",
 "message":{"content":[{"type":"text","text":"[Request interrupted by user]"}]}}
```

Claude, manual compaction and the two plan decisions (synthetic):

```json
{"type":"system","subtype":"compact_boundary","timestamp":"2026-01-01T11:00:00.000Z",
 "compactMetadata":{"trigger":"manual","preTokens":60000,"postTokens":20000,"durationMs":12000}}
{"type":"user","timestamp":"2026-01-01T10:50:00.000Z",
 "permissionDecision":{"decision":"accept","source":"user_temporary","grantScope":"session"},
 "message":{"content":[{"type":"tool_result","tool_use_id":"toolu-3","is_error":false}]},
 "toolUseResult":{"plan":"<text removed>","isAgent":false,"filePath":"<path removed>"}}
{"type":"user","timestamp":"2026-01-01T10:55:00.000Z",
 "permissionDecision":{"decision":"reject","source":"user_reject"},
 "message":{"content":[{"type":"tool_result","tool_use_id":"toolu-4","is_error":true}]},
 "toolUseResult":"<text removed>"}
```

Claude, subagent link (main file result, then subagent file):

```json
{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"toolu-9"}]},
 "toolUseResult":{"agentId":"ab12","status":"completed","...":"removed"}}
{"type":"user","agentId":"ab12","isSidechain":true,"parentUuid":null,"promptId":"p-1","timestamp":"2026-01-01T10:01:00.000Z"}
```

Copilot, human prompt, usage record and permission pair:

```json
{"type":"user.message","id":"e-1","parentId":"e-0","timestamp":"2026-01-01T10:00:00.000Z",
 "data":{"content":"<text removed>","delivery":"idle","interactionId":"i-1"}}
{"type":"session.usage_record","id":"e-2","parentId":"e-1","timestamp":"2026-01-01T10:00:03.000Z",
 "data":{"usage":{"inputTokens":20000,"cacheReadTokens":18000,"cacheWriteTokens":0,"outputTokens":300,"apiCallId":"c-1"}}}
{"type":"permission.requested","id":"e-3","data":{"requestId":"r-1","permissionRequest":{"kind":"shell","toolCallId":"tc-1"},"permissionMode":"manual"}}
{"type":"permission.completed","id":"e-4","data":{"requestId":"r-1","toolCallId":"tc-1","result":{"kind":"approved"},"decisionSource":"human_response"}}
{"type":"abort","id":"e-5","data":{"reason":"user_initiated"}}
```

Copilot, plan mode (approval, exit, a rejection, `interactive`), two permission
results and manual compaction (synthetic; ids and the `<text removed>` marker
are invented):

```json
{"type":"session.mode_changed","id":"e-6","data":{"previousMode":"interactive","newMode":"plan"}}
{"type":"human_response.recorded","id":"e-7","data":{"requestId":"r-2","toolCallId":"tc-2","actor":"human_response",
 "response":{"responseKind":"exit_plan_mode","approved":true,"selectedAction":"autopilot","autoApproveEdits":true}}}
{"type":"session.mode_changed","id":"e-8","data":{"previousMode":"plan","newMode":"autopilot"}}
{"type":"human_response.recorded","id":"e-10","data":{"requestId":"r-3","toolCallId":"tc-3","actor":"human_response",
 "response":{"responseKind":"exit_plan_mode","actions":["autopilot","interactive","exit_only"],
  "approved":true,"selectedAction":"exit_only","autoApproveEdits":false}}}
{"type":"session.mode_changed","id":"e-11","data":{"previousMode":"plan","newMode":"interactive"}}
{"type":"human_response.recorded","id":"e-12","data":{"requestId":"r-4","toolCallId":"tc-4","actor":"human_response",
 "response":{"responseKind":"exit_plan_mode","actions":["autopilot","interactive","exit_only"],
  "approved":false,"feedback":"<text removed>","...":"summary, planContent and recommendedAction removed"}}}
{"type":"human_response.recorded","id":"e-13","data":{"requestId":"r-5","toolCallId":"tc-5","actor":"human_response",
 "response":{"responseKind":"exit_plan_mode","actions":["autopilot","interactive","exit_only"],
  "approved":true,"selectedAction":"interactive","autoApproveEdits":false}}}
{"type":"human_response.recorded","id":"e-16","data":{"requestId":"r-8","toolCallId":"tc-8","actor":"human_response",
 "response":{"responseKind":"ask_user","content":{},"action":"cancel","...":"message and requestedSchema removed"}}}
{"type":"permission.completed","id":"e-14","data":{"requestId":"r-6","toolCallId":"tc-6",
 "result":{"kind":"denied-no-approval-rule-and-could-not-request-from-user"},"decisionSource":"unattended_fallback"}}
{"type":"permission.completed","id":"e-15","data":{"requestId":"r-7","toolCallId":"tc-7",
 "result":{"kind":"cancelled","reason":"Session aborted"}}}
{"type":"session.compaction_complete","id":"e-9","data":{"trigger":"manual","outcome":"applied","success":true,
 "preCompactionTokens":40000,"postCompactionTokens":36000}}
```

## Answers in short

| # | Question | Claude | Copilot |
| --- | --- | --- | --- |
| 1 | Prompt start, first request, context size | Yes: `user` row with `origin.kind == "human"` and the rules above; first `assistant` in the `parentUuid` chain; input + cache read + cache write | Yes: `user.message` with no `agentId` or `source`; first `session.usage_record` after it; `inputTokens` probably includes cache read |
| 2 | Compaction, interrupt, question, plan mode | Compaction (`trigger` auto or manual), interrupt, question (`AskUserQuestion`): yes. Plan approval and rejection: both visible on the `ExitPlanMode` result (`user_temporary` against `user_reject`), from one interactive session | Compaction (`trigger` threshold or manual), interrupt (`abort`), question (`ask_user`): yes. Plan mode exists; approval (`selectedAction` `autopilot` or `interactive`) and exit without running (`exit_only`, two sessions) all have `approved` true and are visible in `human_response.recorded` plus the mode change; `recommendedAction` is not always `autopilot`, so key on `selectedAction`. A rejection ("Suggest changes") is `approved` false plus `feedback`, with no `selectedAction` and no mode change (one session, 1.0.125). A cancelled `ask_user` form (owner-reported Esc) is `action` `cancel` with empty `content` (one call, 1.0.125) |
| 3 | Subagents | Timestamps present, order not guaranteed; tie by `toolUseResult.agentId` and `promptId` | Same file; tie by `toolCallId` and `parentId`; order nearly sorted |
| 4 | Blocked time | Not separable; upper bound only; #78 sources untested | Yes: request to completion, split by `decisionSource` |
| 5 | Copilot | n/a | see above |
| 6 | Version stability | Mostly stable on 2.1.302 to 2.1.335, with exceptions: `sentAtMs`, `turnPromptId` and `interruptedMessageId` are not stable, and the compaction fields were seen in only 2 of the 5 versions (3 samples too small to show absence); older versions untested | Large drift 1.0.92 to 1.0.125; guard everything |

## Signals that are not available

- **Claude: time blocked on a permission prompt**, separate from tool
  execution. Not recorded (Q4).
- **Copilot: `approved` as a flag that separates exit from approval.**
  `approved` is true for `exit_only` and `interactive` too, so it does not tell
  an exit apart from an approval to run; `selectedAction` does. `approved` is
  false for the one plan rejection observed (1.0.125), which is a signal, but
  from one session only.
- **Copilot: the choice made in the "Enable autopilot mode" submenu.** The
  owner reports that it waits inside the `exit_plan_mode` call (the 179.3 s
  wait itself is observed; the submenu is not shown in the file). No trace of
  the chosen entry was observed: `permissionMode` and
  `assistedApprovalAssessment` on later requests hold the same values on
  autopilot and non-autopilot requests.
- **Copilot: a rejection with an empty `feedback`, and a plan-screen Esc.**
  Neither was observed (see "What could not be determined"). A cancelled
  `ask_user` form (owner-reported Esc) was observed once (`action == "cancel"`).
- **Plan mode or manual compaction on a larger sample.** Claude: one session
  for both. Copilot: five sessions for plan mode (one rejection) and one
  session for manual compaction.
- **Claude and Copilot: a correction or a clarifying question that is plain
  text.** Needs text classification, which is out of scope (a separate issue).
- **Claude: per-tool execution duration.** Only `Glob` records it.
- **Copilot: context size at every prompt.** Only the per-request `inputTokens`
  proxy; direct context size only at compaction and shutdown.
- **Either CLI before the versions listed.** Older transcripts were pruned or
  not present.
- **Other users.** This is one user's data; ADR-0017 forbids reading anyone
  else's.

## What could not be determined

- Why 68 of 3,128 Claude human prompts have a broken `parentUuid` chain.
- Why 122 of 1,771 `Agent` results do not resolve to a subagent file.
- Whether Copilot `cacheWriteTokens` are part of `inputTokens`, and why 254
  prompts have no usage record.
- The meaning of `user_abort` against `user_initiated` in Copilot.
- Anything about Claude 2.0.x or Copilot versions older than 1.0.92.
- Which plan-review option the owner picked in the second Copilot session
  (`exit_only` is read; that it is option 3 is inferred), and whether the
  owner's "reject a plan" step in the first Copilot session was the shell
  permission refusal.
- Still open after the 2026-12-12 sessions: how an Esc on the plan screen is
  recorded (not observed: the owner reports the Esc of the third session was on a question form,
  not on the plan screen); `autopilot_fleet`, which the reviewer found defined
  in the CLI bundle (from the CLI code, not from a session file; not re-checked
  here) but which no recorded `actions` list ever offered (all six lists
  held the same three values); a rejection with an empty `feedback` (the one
  observed was non-empty); whether the key sets of a rejection and of the
  `interactive` answer hold across versions (each is one session, on 1.0.125);
  whether an ordinary answer to an `ask_user` form on 1.0.125 also writes
  `action`; which entry of the "Enable autopilot mode" submenu was chosen;
  whether `recommendedAction` follows anything but the model's choice; and the
  cause of the 1.0.97 `cancelled` row without an `abort` event, of the
  1.0.103-unstable `unattended_fallback` row with
  `denied-interactively-by-user`, and what the `input-request-journal` files
  hold.
- **How to observe an Esc on the plan screen** (a recipe, not yet done): give a
  prompt that needs no clarifying question; if a question form still appears,
  answer it without Esc; press Esc only on the "Plan Ready for Review" screen;
  optionally also choose "Suggest changes" with empty text, to observe an empty
  `feedback`. Then read only the structure of the `exit_plan_mode` response
  (keys and values from the fixed vocabularies).
- Whether the second Claude plan approval was an extra step or part of the
  owner's "reject" step (the file shows approve, reject, question, approve,
  compact).
- Why the first Copilot interactive session records 1.0.121 while the owner
  reported 1.0.124, and
  why the history holds a Claude 2.1.335 transcript newer than the installed
  CLI.
- The cause of the Claude version cut-off (see Limits), and whether
  `interruptedMessageId` and compaction are written by 2.1.335 (the sample has
  two interrupts without the id and no compaction).
- Whether the `PermissionRequest` hook or OpenTelemetry `tool_decision` event
  would give the start and end of a permission wait (#78, untested).

## Privacy note

Only structure, counts and time differences were taken from the author's own
session files, under ADR-0017. No prompt, response or tool text, path, name or
identifier from a real session is in this document or in the pull request. The
throw-away headless runs and the owner-run interactive sessions used a throw-away repository and invented prompts; only structure was recorded from them. For the three sessions of 2026-12-12 and the later recounts, only key names, enum values from the CLI's fixed vocabularies, counts, order and durations were read, no session id, time or path is recorded here, and the file that holds edit before and after text was not opened.
