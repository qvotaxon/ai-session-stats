# Investigation: prompt-level signals in Claude Code and Copilot CLI transcripts

- Status: Complete
- Date: 2026-12-11
- Issue: qvotaxon/ai-session-stats#249
- Epic: qvotaxon/ai-session-stats#247
- Builds on: `docs/investigations/ai-usage-data-inventory.md` (#66)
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
| Claude Code transcripts | 160 main transcripts and 1,691 subagent transcripts, about 246,000 lines in total. The lines span 2026-10-28 to 2026-12-11. |
| Claude Code versions seen in the `version` field | 2.1.302, 2.1.322, 2.1.332, 2.1.334, 2.1.335. The CLI used for the live checks was 2.1.334. |
| Copilot CLI session state | 101 sessions (`events.jsonl`), about 189,000 events. |
| Copilot CLI versions seen in `session.start` | 1.0.92 to 1.0.121, including `unstable` builds and `0.0.0`. The CLI used for the live checks was 1.0.121. |
| Live runs | Three short `claude -p` runs in an empty throw-away repository, to produce plan-mode, `ExitPlanMode` and `/compact` examples (see Q2). Their transcripts were read for structure only and are not part of this repository. |

Limits that apply to every answer:

- **The "indexed history" is only what is still on disk.** Claude deletes
  transcripts after `cleanupPeriodDays` (default 30, see #66), so the oldest
  Claude version available is 2.1.302. The 2.0.77 format described in #66 could
  not be re-tested, and nothing here claims that it behaves like 2.1.x.
- **One user, one machine.** Counts show what occurs, not how often it occurs
  for other people. The sample has no plan-mode use and no manual compaction
  (see Q2).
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
5. `origin.kind == "human"`.

Evidence for the `origin` rule, over the 160 main transcripts (counts are
lines):

| Kind of `user` line | `origin.kind` | `promptSource` | Lines |
| --- | --- | --- | --- |
| Typed prompt | `human` | `typed` | 2,980 |
| Prompt typed while the agent was busy | `human` | `queued` | 72 |
| Prompt from a headless run | `human` or absent | `sdk` | 49 + 7 |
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
  for 4,233 of 4,327 prompts (97.8%). The other 94 prompts have a broken chain
  (not investigated further), so a reader must fall back to "next assistant line
  in time order" and count the fallbacks.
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
  assistant line was a median of 3.6 s and a 90th percentile of 10.6 s
  (4,115 prompts), so it can serve as a time-to-first-response measure.
- Time from prompt line to first assistant line has a median of 5.0 s but a
  90th percentile of 229 s and a maximum of about 13 days. The long values are
  prompts that were queued or resumed after a break, so do not use the plain
  difference as "agent latency" without that filter.

### Q2. How are compaction, interruption, `AskUserQuestion` and plan mode recorded?

**Compaction (observed, automatic only).** 74 compactions occurred (68 in main
transcripts, 6 in subagents). Each is the sequence `system` row with
`subtype == "compact_boundary"`, then a `user` row with `isCompactSummary ==
true` and `isVisibleInTranscriptOnly == true`, then fresh `attachment` rows.
The `compact_boundary` row carries `compactMetadata` with `trigger`,
`preTokens`, `postTokens`, `durationMs`, `cumulativeDroppedTokens` and, in
most rows, `preservedSegment` and `preservedMessages`. Every observed trigger
is `auto`. **A manual `/compact` was not observed.** An attempt to run it
through `claude -p --continue "/compact"` wrote no `compact_boundary` row; the
text was treated as an ordinary prompt, so manual compaction could not be
tested without an interactive session. Whether a manual compaction records
`trigger: "manual"` is therefore unverified.

**User interruption (observed).** An interrupt is a `user` row whose content is
a text block starting with a fixed CLI marker, `[Request interrupted by user]`
(43 rows) or `[Request interrupted by user for tool use]` (9 rows). It has no
`origin`. `interruptedMessageId` is set on 45 `user` rows in main transcripts
(the interrupted message), so it is not on every interrupt row; the marker text
is the reliable test, the id is an extra link. `isAbortedMidStream` on an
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

**Plan mode (tested on 2.1.334, rejection only).** The local history contains
no plan-mode use at all (no `plan_mode` attachment, no `ExitPlanMode` call, no
`permissionMode` other than `auto`), so this was tested with two `claude -p
--permission-mode plan` runs. What was recorded:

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

**What this does not show:** how an *interactive* approval or rejection is
recorded. `-p` cannot approve. The approval record (a `permissionDecision`
with a `source` of `user_temporary`, or a different `toolUseResult`) is
therefore unverified; `plan_mode_exit` and the `permissionMode` change are the
only signals confirmed, and they say that plan mode ended, not whether the user
approved the plan.

### Q3. Subagent transcripts: timestamps, ordering and the link to the starting tool call

- **Timestamps are present on every conversation line** (`user`, `assistant`,
  `attachment`, `system`). The 35,795 subagent lines without one are the 35,787
  `api-request-blob` lines and 8 `fork-context-ref` lines.
- **Order is not guaranteed.** Only 827 of 1,691 subagent files have
  non-decreasing timestamps. The same holds for main transcripts: 1,019 of 1,851
  files contain at least one conversation line with a timestamp earlier than a
  line before it, mostly `attachment` rows (1,477 cases), then `assistant` (393)
  and `user` (162). Half of the backwards steps are under 0.4 s, but the 90th
  percentile is about 46 minutes, so some are replayed or resumed lines. Read
  lines by `parentUuid`, or sort by `timestamp`, and never rely on file order
  for durations.
- **The link to the starting call.** In the main transcript, the `Agent` tool
  call has an `id`. Its `tool_result` row has `toolUseResult.agentId`, and the
  subagent transcript is `<sessionId>/subagents/agent-<agentId>.jsonl`. This
  resolved for 1,649 of 1,771 results (93.1%). Reasons for the 122 misses were
  not investigated (a missing file is one candidate). Every line in a subagent
  file carries `agentId`, `isSidechain: true` and `attributionAgent`; the first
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

- Every tool `user` row carries `permissionDecision: { decision, source, ... }`.
  Observed `source` values: `config` (6,856), `user_temporary` (182), `hook`
  (18), `user_reject` (1). `source == "user_temporary"` or `"user_reject"`
  means a human was asked, so the *fact* of a prompt is recorded. Extra keys:
  `reasonType` (`classifier`, `mode`, `other`, `hook`, `rule`,
  `subcommandResults`), `grantScope` (`once`), `reasonCode`.
- There is no timestamp for "prompt shown" or "answered". The only available
  value is `tool_result.timestamp - tool_use.timestamp`, which holds waiting
  time plus execution time together. Measured on `Bash` calls: median 1.8 s when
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

**Which source would give it.** #78 names two candidates from the Claude
documentation: a `PermissionRequest` hook (fires when a prompt is about to
show, so it gives the start) and the OpenTelemetry `tool_decision` event. Neither was
tested here and neither is in the transcript. Without a prompt-end timestamp a
`PermissionRequest` start time also cannot give the end. That belongs to #78.

### Q6 (Claude). Stability across the versions seen

Observed over 2.1.302 to 2.1.335 (about six weeks, so a narrow window):

| Signal | Stable across all 5 versions | Note |
| --- | --- | --- |
| `origin.kind`, `promptSource`, `promptId`, `turnOrigin`, `turnPosition` | yes | present in every version, including the two small samples (2.1.322: 29 lines, 2.1.332: 98 lines) |
| `permissionDecision` on tool results | yes | |
| `compact_boundary` and `isCompactSummary` | seen in 2.1.302 and 2.1.334 | no compaction in the other three versions' small samples; not tested there |
| `interruptedMessageId` | seen in 2.1.302 and 2.1.334 | not in 2.1.322, 2.1.332, 2.1.335 samples; may be a sample effect |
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
worked) or `queued` (24). Old rows have no `delivery`.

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
`threshold`. The complete event has `preCompactionTokens`,
`postCompactionTokens`, `tokensRemoved`, `success`, `summaryContent` and, from
newer versions, `outcome` (`applied` 619, `cancelled` 4). A manual compaction
was not observed (not tested interactively).

**Clarifying questions.** The `ask_user` tool (239 calls). Its answer is a
`human_response.recorded` event (`requestId`, `toolCallId`, `actor`,
`response`; 158 events, `actor` always `human_response`), and the time to answer
is `tool.execution_start` to `tool.execution_complete` of that call: median
79 s, 90th percentile 586 s. Of 239 calls only 158 have a recorded human
response; the other 81 were not explained.

**Plan mode.** Not observed. There is no plan-related tool among the 20,906 tool
starts and `user.message.data.agentMode` is only ever `interactive` (46 rows).
Plan mode was not tested: the non-interactive mode cannot ask the user, and no
interactive session was driven for this investigation. **Undetermined.**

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
time and execution time can be told apart. The 8 events without
`decisionSource` look like an older format and should be treated as unknown.

### Q6 (Copilot). Stability across the versions seen

Field presence changes a lot between 1.0.92 and 1.0.121:

| Signal | Versions where it was seen |
| --- | --- |
| `permission.requested` / `permission.completed` | 21 sessions over the whole range |
| `session.compaction_start`, `abort` | whole range; `outcome` on compaction only in newer builds |
| `model.*` events with `ttftMs` and `responseUsage` | 1.0.94 to 1.0.105 only |
| `external_tool.*` | up to 1.0.108 |
| `data.delivery` on `user.message` | absent on 124 rows (older sessions) |
| `decisionSource` | absent on 8 of 239 completions |

Needs a version guard: all of the above. The `usage_record` event is the most
consistent token source (10,797 events across the range).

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

## Answers in short

| # | Question | Claude | Copilot |
| --- | --- | --- | --- |
| 1 | Prompt start, first request, context size | Yes: `user` row with `origin.kind == "human"` and the rules above; first `assistant` in the `parentUuid` chain; input + cache read + cache write | Yes: `user.message` with no `agentId` or `source`; first `session.usage_record` after it; `inputTokens` probably includes cache read |
| 2 | Compaction, interrupt, question, plan mode | Compaction and interrupt: yes. Question: `AskUserQuestion` tool, yes. Plan mode: signals confirmed, approval record unverified. Manual compaction untested | Compaction, interrupt (`abort`), question (`ask_user`): yes. Plan mode: not observed. Manual compaction untested |
| 3 | Subagents | Timestamps present, order not guaranteed; tie by `toolUseResult.agentId` and `promptId` | Same file; tie by `toolCallId` and `parentId`; order nearly sorted |
| 4 | Blocked time | Not separable; upper bound only; #78 sources untested | Yes: request to completion, split by `decisionSource` |
| 5 | Copilot | n/a | see above |
| 6 | Version stability | Stable on 2.1.302 to 2.1.335 except `sentAtMs`, `turnPromptId`; older versions untested | Large drift 1.0.92 to 1.0.121; guard everything |

## Signals that are not available

- **Claude: time blocked on a permission prompt**, separate from tool
  execution. Not recorded (Q4).
- **Claude: how an interactive plan was answered** (approved or rejected).
  Confirmed only that plan mode started and ended.
- **Claude and Copilot: a correction or a clarifying question that is plain
  text.** Needs text classification, which is out of scope (a separate issue).
- **Claude: per-tool execution duration.** Only `Glob` records it.
- **Claude: manual compaction trigger**, and **Copilot: manual compaction.**
  Not observed.
- **Copilot: plan mode and any approval of a plan.** Not observed.
- **Copilot: context size at every prompt.** Only the per-request `inputTokens`
  proxy; direct context size only at compaction and shutdown.
- **Either CLI before the versions listed.** Older transcripts were pruned or
  not present.
- **Other users.** This is one user's data; ADR-0017 forbids reading anyone
  else's.

## What could not be determined

- Why 94 of 4,327 Claude prompts have a broken `parentUuid` chain.
- Why 122 of 1,771 `Agent` results do not resolve to a subagent file.
- Whether Copilot `cacheWriteTokens` are part of `inputTokens`, and why 254
  prompts have no usage record.
- The meaning of `user_abort` against `user_initiated` in Copilot.
- Anything about Claude 2.0.x or Copilot versions older than 1.0.92.
- Interactive plan approval, manual compaction, and the `PermissionRequest` /
  OpenTelemetry sources named in #78.

## Privacy note

Only structure, counts and time differences were taken from the author's own
session files, under ADR-0017. No prompt, response or tool text, path, name or
identifier from a real session is in this document or in the pull request. The
throw-away test runs used an empty repository and invented prompts.
