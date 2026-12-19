# Metrics

This page defines every figure that Home and the MSDC harness page show, and the session counts the readers produce (user turns, assistant turns, interruptions, permission denials and input tokens): what it means, how it is computed, and its threshold, or an explicit statement that none applies. The UI follows this page and nothing else: a colour, a badge or a comparison that is not defined here does not exist. The design rules for showing them are in [design-system/components.md](design-system/components.md) (KPI tile, Meter) and [design-system/patterns.md](design-system/patterns.md#honest-metrics).

## Rules for every metric

- **The thresholds are observation-based.** They come from the owner's own per-version history, not from a benchmark. They are revisited when more data exists. Until then they are a prompt to look, not a verdict.
- **Colour is never the only signal.** A figure always shows its number or text. A status is always a badge with an icon and text, or text next to a meter, never a colour on its own. The meter's colour repeats the text beside it.
- **Own data only.** Every figure is computed from the running user's own indexed sessions (ADR-0017). There is no comparison with other people.
- **A small sample gets no colour.** A failure rate is judged only with at least 100 tool calls or 100 hook runs. Below that the page shows the figures and says "too little data" where there is room, and no status.
- **Owner decision (session): thresholds decide on the value as shown, so 4.95 to 4.99% warns, 1.95 to 1.99% warns, and 25.04% remaining counts as 25.0%.** A percentage is shown with one decimal, and the threshold is compared with that shown value, so a figure and its status always agree.
- **One rounding rule, half up, in whole numbers.** A failure rate is held in tenths of a percent, `round(1000 x failures / total)`, rounded half up in integer arithmetic, so every midpoint behaves the same: 4.95% is 5% and warns, 4.945% is 4.9% and does not, 1.95% is 2% and warns, 1.945% is 1.9% and does not. An allowance is a reported used percentage: it is read to hundredths, subtracted from 100% in whole hundredths, clamped to 0 to 100% and rounded half up to tenths, so 24.95% remaining is 25% (warning), 25.05% is 25.1% (no status), 9.95% is 10% (destructive) and 10.05% is 10.1% (warning).
- **One display format.** Every percentage, on Home and on the Harness page, has one decimal where it needs one and no trailing ".0": "5%", "5.4%", "24.9%", "0%". The text and the threshold decision come from the same function, so they cannot drift apart.
- **Only one comparison exists:** Sessions active against the 7 days before. No other figure is compared with a past period. A failure percentage is a share of a total, not a comparison with a past period.
- **No red for the failure rates.** The failure rates have a warning level only. Red (destructive) is used only for the allowance.
- **Every info dialog ends with the privacy sentence for the figure's data source.** For figures from your own transcripts it reads: Session Insights calculates these figures on this machine, from your own transcripts only. They are never sent anywhere.

## Summary

| Figure | Where | Threshold |
|---|---|---|
| Sessions active | Home | none; compared with the 7 days before |
| Sessions indexed | Home | none |
| Tokens recorded | Home | none |
| Tool failures | Home | warning from 5%, at least 100 tool calls |
| Claude allowance, remaining | Home | warning at 25% or less, destructive at 10% or less |
| Recent sessions rows (lifetime tokens, tool calls, last activity) | Home | none |
| Session evidence | Harness | none |
| Health-event attribution | Harness | none |
| Hook failures (total line) | Harness | warning from 2%, at least 100 hook runs |
| Tool failures (per version) | Harness | warning from 5%, at least 100 tool calls |
| Hook failures (per version) | Harness | warning from 2%, at least 100 hook runs |
| Sessions, Usage (per version) | Harness | none |
| User turns | Session detail (API only) | none |
| Assistant turns | Session detail (Overview KPI, Usage card) | none |
| Subagent assistant turns | Session detail (Overview KPI, Usage card) | none |
| Interruptions | Session detail (API only) | none |
| Permission denials | Sessions (Guards) and session detail | none |
| Permission denials by who decided | Session detail (Overview tile, Usage Guards card) | none |
| Input tokens | Every token figure | none |

## Home

### Sessions active

- **Meaning:** how many sessions were active in the last 7 days.
- **Computation:** the number of indexed sessions whose last activity (`LastActivityAt`) is within 7 days before the snapshot, up to the snapshot (`RecentlyActiveSessions`). Both ends are included.
- **Comparison:** the tile also shows `previousWeekActiveSessions`, the number of sessions whose last activity fell in the window from 14 days back up to, but not including, 7 days back. The two windows never overlap.
- **Lower bound:** `LastActivityAt` is one timestamp per session. A session that was active in both weeks has only its latest timestamp, so it counts only in the recent window. The previous-week figure is therefore a lower bound. Describe it as "sessions whose last activity fell in that window", never as "sessions active that week". The tile says "(lower bound)".
- **Threshold:** none. It is a plain count that is neither good nor bad, and the comparison is not coloured.

### Sessions indexed

- **Meaning:** how many sessions the app has indexed, all history.
- **Computation:** the number of indexed sessions (`TotalSessions`).
- **Threshold:** none. A plain count that is neither good nor bad. No comparison.

### Tokens recorded

- **Meaning:** the tokens recorded in the indexed sessions, all history. It is not a balance and not what remains of an allowance.
- **Computation:** the sum of the total tokens (input (uncached), output, cache read and cache write; reasoning tokens are part of output and are not added again) of every indexed session (`TotalTokens`). Shown compact ("2M").
- **Threshold:** none. A plain count that is neither good nor bad. No comparison.

### Tool failures

- **Meaning:** how many tool calls failed, and what share of all tool calls that is. Part of the baseline is normal: denied actions and command errors count as failures.
- **Computation:** failures = the sum of the failed tool calls of every indexed session (`ToolFailures`); calls = the sum of all tool calls (`ToolCalls`); rate = failures / calls, all history. The tile shows the failure count as its value and the rate in its context line.
- **Threshold:** warning from 5% (the rate as shown is 5% or more), only with at least 100 tool calls. No red. Below 100 calls the tile stays neutral and says "Too little data: needs 100 calls" in the context line. Observed baseline: 2.2% (20 of 903), 2.4% (13 of 540), 5.4% (11 of 204), about 2.7% overall.
- **Status:** a warning badge "Warning: 5% or more" with an icon.

### Recent sessions rows

Each of the last three sessions by activity shows three figures. None has a threshold or a comparison.

- **Lifetime tokens:** the total tokens of that session (input (uncached), output, cache read and cache write), shown compact. "Lifetime" means the whole session, including its resumed parts, not a period.
- **Tool calls:** the number of tool calls in that session.
- **Last activity:** when the session last had activity, shown as relative time (the exact time is in the tooltip). It is the same `LastActivityAt` that the Sessions active window uses.

The update banner (the count of available plugin updates) and the installed plugin versions are inventory of what is installed, not metrics: they have no threshold and no comparison.

### Claude allowance (5-hour limit, 7-day limit)

- **Meaning:** how much of a Claude subscription limit is left, as Claude Code reports it through its status line. It is the share remaining, not the share used.
- **Computation:** remaining % = 100 - the used percentage that Claude Code reports for that window, clamped to 0 to 100 and rounded as described under "One rounding rule". A window shows its reset time when Claude Code reports one. A "Stale" badge shows when Claude Code has not reported lately.
- **Threshold:** warning at 25% remaining or less, destructive (red) at 10% remaining or less. The meter takes the warning or destructive colour, and the page shows a badge ("Low" at 25% or less, "Very low" at 10% or less) and the percentage as text. The meter's accessible value text includes the state.

## MSDC harness page

### Session evidence

- **Meaning:** how many sessions carry harness-version evidence, out of all sessions.
- **Computation:** sessions with at least one harness observation that names a version (`SessionsWithVersionEvidence`), against all indexed sessions (`TotalSessions`).
- **Threshold:** none. A coverage figure, not a quality figure.

### Health-event attribution

- **Meaning:** how many tool calls and hook runs could be attributed to a harness version, out of all of them, and how many remain unattributed.
- **Computation:** attributed = the tool calls and hook runs in version-attributed activity (`AttributedHealthEvents`); total = all tool calls plus hook runs of every session (`TotalHealthEvents`); unattributed = total - attributed.
- **Threshold:** none. A coverage figure.

### Hook failures, total line

- **Meaning:** how many hook runs failed, and what share of all hook runs that is, all indexed history, whether or not a harness version is attributed.
- **Computation:** failures = the sum of failed hook runs of every indexed session (`HookFailures`); runs = the sum of all hook runs (`Hooks`); rate = failures / runs. Home does not show hooks.
- **Threshold:** warning from 2% (the rate as shown is 2% or more), only with at least 100 hook runs. No red. Below 100 runs the line says "too little data for a verdict" and shows no status. Observed baseline: 0.9% (8 of 903), 0.0% (0 of 411), 0.0% (0 of 123), about 0.6% overall.
- **Status:** a warning badge "Warning: 2% or more" with an icon.

### Per-version table

Rows are separated by provider, harness version and recorded CLI version.

- **Sessions:** the distinct sessions that have an observation of that version. A session that spans an update counts in more than one row, so the rows can overlap. Threshold: none.
- **Usage:** how often the harness version of the row was started, as "N starts" (`activations`). A start is one session start, not one session: a Claude session that starts, resumes and is compacted has three. Starts are split by evidence: those read from the `msdc-harness-version:` line (`contractActivations`) and those read from the install path only (`hookPathActivations`). Only the second kind is "inferred", and it shows as "(N inferred)". The two kinds add up to the starts. Copilot skill calls that name the version show next to the starts, as "N skill calls" (`directInvocations`); a row with only skill calls shows only those. A skill call is not a start. Threshold: none.
- **Tool failures:** failures / calls of the activity attributed to that version, as "failures / calls (rate)". Threshold: the same as Home's tool failures, warning from 5% with at least 100 tool calls in that row, no red. A row that is warned shows the text inside a warning badge with an icon. "Not attributed" shows when the row has no calls, for example a row that only holds Copilot skill invocations. A Copilot `sessionStart` hook that prints the version line starts a version window, and main-session tool calls and hooks are attributed to it; skill invocations carry their own version but start no window, and subagent activity is not attributed.
- **Hook failures:** the same, for hook runs: warning from 2% with at least 100 hook runs in that row, no red.

These are session-health comparisons, not a measure of how well a plugin component works. Projects, models and task difficulty differ, so no causal verdict follows from a coloured cell.

### Version evidence and session health, info dialog

**Title:** Version evidence and session health

**Lead:** How often tool calls and hooks failed under each harness version you ran.

**Use it to**
- Check whether tool or hook failures went up or down after a harness update.
- Decide whether a harness version is worth a closer look.
- Judge how much of your activity a comparison rests on before you trust it.

**Callout:** Failure rates show how smoothly sessions ran, not whether a harness version makes you more effective.

**What the terms mean**
- **Harness version:** the version of the MSDC harness plugin that was loaded when the activity happened.
- **Start:** a moment the harness was loaded and reported its version. For Claude, that is a new, resumed or compacted session; for Copilot, a session start.
- **Tied to a version:** a tool call or hook that began after a start counts for that start's version, until the next start.
- **Failure rate:** failed tool calls, or failed hook runs, out of all of them tied to that version.
- **Session evidence:** sessions that name a harness version, out of all your sessions.
- **Health-event attribution:** tool calls and hook runs tied to a version, out of all of them.

**About the data**
- Tool calls and hooks of subagents are never tied to a version.
- Copilot skill calls name a version but start nothing, so no activity is tied to them.
- Activity before the first start of a session, or at the same moment as a start, is not tied to a version.
- A start that printed nothing from the harness is not counted and changes nothing.
- When the version line and the install folder disagree, or the folder names more than one version, that start's version is unknown, and so is everything until the next start.
- If any start in a session has no time recorded, nothing in that session is tied to a version.

**Reading the figures**
- A session that spans a harness update appears in more than one row, so rows can overlap.
- Below 100 tool calls or hook runs, a row gets no warning, and a difference between rows says little.
- Rows can differ because of the projects, models and tasks you worked on, not only the version.
- Figures are rebuilt each time the app starts, so they can change after an app update.

**How it is calculated**
- Claude: when a session starts, resumes or is compacted, the harness's start-up output names its version. Harness 0.34.1 and later print a version line. For older versions, the version is read from the folder the harness is installed in.
- Copilot: a start counts when Copilot's session-start hook prints the harness's version line.
- A tool call or hook is tied to the last start before it, if it began after that start.
- Formula: `failure rate = failures ÷ tool calls (or hook runs) tied to this version`

### Usage, info dialog

**Title:** Usage

**Lead:** How often you started each harness version, and how sure that version is.

**Use it to**
- See which harness versions you actually ran, and how often.
- Judge how many starts a row's failure rates rest on.
- Find old installs that still run a harness version before 0.34.1.

**What the terms mean**
- **Start:** a moment the harness was loaded and reported its version. For Claude, that is a new, resumed or compacted session; for Copilot, a session start. One session can have several starts.
- **Inferred:** the version was read from the folder the harness is installed in, because the harness did not print its version line.
- **Skill call:** a Copilot skill from the harness that named this version. It is not a start.

**About the data**
- One start counts once, however many start-up messages it wrote.
- A start whose version is unknown is on no row.
- Each skill call that names the harness and this version counts once. A skill call without a version is on no row.

**Reading the figures**
- Usage can be higher than Sessions, because one session can have several starts.
- An inferred version is very likely right, but the harness did not confirm it.

**How it is calculated**
- Starts with a version line and inferred starts are counted separately and added up.
- Formula: `starts = starts with a version line + inferred starts`
- Skill calls are counted from Copilot's skill events that name the harness and a version.

## Session counts

These counts are produced by the Claude and Copilot session readers from the running user's own transcripts. None has a threshold or a comparison with a past period. They are re-read from the transcripts at the first start after an update.

### User turns

- **Meaning:** how many prompts the user wrote in the session. A user turn is a prompt the user wrote for the model; commands and CLI output are not.
- **Claude:** a user row of the main transcript, other than a tool result, a meta row or a row written for a tool use, whose `origin` is absent or human. These rows are not counted:
  - a compaction summary;
  - the two interrupt markers (see Interruptions);
  - a command or its output: rows that start with `<command-` (slash commands), `<local-command-` (local command output) or `<bash-` (bash-mode input and output). Slash commands, including those that expand into a model prompt, are not counted. When the session has no custom or AI title, a leading slash command or bash-mode row still names it; local command output does not.

  Headless prompts without an `origin` are counted. A typed prompt that starts with a tag or with marker text is counted, because the marker rows are matched by their full text. Subagent transcripts add no user turns.

  A prompt opened from an editor can hold two text blocks: IDE context (a block that is a whole `<ide_name>...</ide_name>` element, such as an opened file or a selection) and then the typed text. It is one row; the typed block is then judged like a single-block prompt, so the rules above for marker text, command rows and report turns apply to it. The prompt text, which feeds the skill analysis and the session title, is the first non-blank block that is not an IDE context block, so IDE context (file paths, selected code) does not reach either. A message with only IDE or blank blocks keeps its first block. A typed block that starts with `<ide_` but is not closed by the same tag is kept as typed text; a typed block that is exactly such a whole element is read as IDE context (known limitation).
- **Copilot:** a `user.message` with no subagent id and no `source` (a missing, empty or non-string value counts as none). Subagent prompts and messages written by the CLI itself (`source`) are not counted. Copilot writes some commands as `user.message` rows that start with "/"; these count as user turns (Claude slash commands do not), so compare user turns within one CLI only. In the owner's own history this is 19 of 1,239 human rows, about 1.5%.
- **Report turns** (the prompts Session Insights sends for its own reports) are excluded for both CLIs. For Copilot a legacy report turn ends only at the next human prompt, not at a message written by the CLI or a subagent.
- **Availability:** API only (`turns.user`). No screen shows it.

### Assistant turns

- **Meaning:** how many turns the main agent took in the session. Subagent turns are not part of the count, so the number says how much the session's own agent did, not how many agents ran.
- **Claude:** the assistant messages of the main transcript, outside a report turn. Subagent transcripts add none here; they are counted separately, see [Subagent assistant turns](#subagent-assistant-turns).
- **Copilot:** an `assistant.turn_start` event outside a report turn. A turn with a non-empty string `agentId` is a subagent turn and is not counted; a missing, empty or non-string `agentId` counts as the main agent. Before this definition Copilot counted every `assistant.turn_start`, subagent turns included. In the owner's own history 4,785 of 14,678 turn starts (32.6%) carried an `agentId`; this was measured on one owner's data on 2026-12-12 and may move.
- **Report turns:** for Copilot, turn starts inside a report turn are not counted. For Claude, a report fork is left out of the index as a whole, and in a session that is not a fork the assistant messages that answer a report prompt are not counted either: a report turn starts at the report prompt row of the main transcript and ends at the next human prompt. Everything else inside the report turn is left out as well, as for Copilot: the token totals, the tokens by model and the API request count, tool calls and tool failures, permission denials, hooks and hook guards, interrupt markers, Agent, Task and Skill uses (so the subagent and skill counts) and the harness evidence of its attachment rows. A tool call belongs to the report turn when the row that started it does, as for Copilot (which decides by the start of the call); a result whose start is unknown is decided by the result row. Subagent transcripts have no report marker of their own, so a subagent row is inside the report turn when its timestamp lies in the time window of the turn: from the report prompt row (included) up to the next human prompt (not included), and open-ended when the report is the last turn. A subagent transcript whose first row lies in that window adds no subagent to the count. A row without a timestamp takes the time of the row before it in the same file; a report prompt without a timestamp starts the window just after the last timestamp seen before it, and a next human prompt without a timestamp ends it just after the last timestamp seen before it. A command, local-command or bash-mode row, an interrupt marker or a tool result does not end the report turn; only a human prompt does. Copilot differs here: a `/command` typed as a message is a human message there, ends the report turn and counts as a user turn, while a Claude slash command is not a user turn and leaves the report turn open, so compare these counts within one CLI. Claude does not expose a cost. The Claude API duration is the cumulative `totalAPIDuration` of the `cost-state` rows and is not filtered, so it includes the report turn. The Copilot API duration is the cumulative shutdown total, which may include report turns, plus the durations of the usage records after the last shutdown that lie outside a report turn (without a shutdown, only those durations); so it is partly filtered. A `SessionStart` hook that runs when a session is resumed with a final report prompt falls inside the open report turn, so its harness activation is not counted (Copilot does the same).
- **After an update:** the session index is held in memory only and is rebuilt from the transcripts at every start, so no stored count carries over. The first start after the update shows lower assistant turn counts for existing Copilot sessions that used subagents, and lower assistant turn, token, API request, tool call, hook, guard, subagent, skill, interruption and permission denial counts, and lower figures on the Harness page, for existing Claude sessions that contain a report prompt (the rows of the report turn are no longer counted); Claude sessions without a report prompt and Copilot sessions without subagents are unchanged. The user turn count does not change.
- **Availability:** session detail: the Assistant turns KPI on the Overview tab (summary) and the Assistant turns card on the Usage tab (detail); both read `turns.assistant` and `turns.subagentAssistant`.

### Subagent assistant turns

- **Meaning:** how many assistant turns subagents took in the session, shown next to the main agent's count (`turns.assistant`, which does not change). Together they say how much of the session was done by the session's own agent and how much by subagents.
- **Copilot:** an `assistant.turn_start` event outside a report turn whose root `agentId` is a non-empty string. A missing, empty or non-string `agentId` is the main agent, as for Assistant turns. Subagent turns inside a report turn are not counted. Main agent turns plus subagent turns equal every `assistant.turn_start` outside a report turn.
- **Claude:** the assistant messages of the subagent transcripts (`subagents/agent-*.jsonl`), counted by distinct message id with the same filter as every Claude message (an id and a model are set, the model is not `<synthetic>`, the row is not an API error, usage is present) and outside a report turn window (see Report turns). Main agent turns plus subagent turns equal the API request count exactly.
- **Overlap rule:** a message id that appears in both a main and a subagent transcript counts once, on the side whose row the reader keeps: the reader keeps one row per message id, the one with more tokens, and the later row when the tokens are equal. The main transcript is read first, so a subagent row wins a tie, and such an id usually counts as a subagent turn; it counts as a main turn only when the main row has more tokens. Nothing is counted twice; for each id that counts as a subagent turn, the main agent's count is one lower. The owner accepted this rule; it is not expected to matter, and a change to the tie rule would be a separate issue because it moves the main agent's count.
- **Report turns:** both CLIs leave subagent turns inside a report turn out, and they decide it differently (see Assistant turns). Copilot decides by the order of events: a turn start after the report prompt and before the next human prompt is inside. Claude decides by time: a subagent row is inside the report turn when its timestamp lies in the window from the report prompt row of the main transcript (included) up to the next human prompt (not included), open-ended when the report is the last turn. A subagent row inside the window is not counted as a subagent turn, like its tokens and API requests; a row outside it is.
- **Comparability:** a Copilot turn is a `turn_start` event and a Claude turn is one API message, so compare the two counts within one CLI only. The session detail shows one session at a time.
- **Missing value:** the API field is an integer for both CLIs, and `0` means no subagent turns. A response without the field (an older backend) is read as not available and shown as "not available", never as 0.
- **Limits:** if Copilot renames `agentId`, the count reads 0 without a warning. A subagent row written into the main transcript would count as a main agent turn (none is known).
- **Availability:** session detail: the Assistant turns KPI on the Overview tab (hint: how many more turns subagents took) and the Assistant turns card on the Usage tab (rows Main agent and Subagents); both read `turns.assistant` and `turns.subagentAssistant`.

### Interruptions

- **Meaning:** how many times the user interrupted the assistant.
- **Claude:** a main-transcript user row whose whole text is one of the two fixed markers, `[Request interrupted by user]` or `[Request interrupted by user for tool use]`. Markers in subagent transcripts are not counted, and neither are markers inside a report turn.
- **Copilot:** an `abort` event with the reason `user_initiated` or `user_abort`, from the main agent (no agent id), outside a report turn. An abort carries a timestamp that counts as session activity, like every other recorded event except a permission event (see Permission denials).
- **Right after a refusal:** an interruption directly after a refused tool call counts both as an interruption and as a permission denial; the two are not merged. "Right after" means, for Claude, that the marker row directly follows the denial row; for Copilot, that the last tool result before the abort (with no user message in between) ended with `denied` or `rejected`. Observed in the owner's own history: 12 Claude markers and 3 Copilot aborts.
- **Limit:** interruptions are recognised by each CLI's fixed marker text and abort reasons. If a CLI changes that text or those reasons, the count reads 0 for that version without any signal. The two CLIs record interruptions differently, so compare interruptions within one CLI only.
- **Availability:** API only (`turns.interruptions`). No screen shows it.

### Permission denials

- **Meaning:** how many tool calls were refused when the CLI asked for permission.
- **Claude:** a user row that carries a permission decision other than accept, or a tool denial kind, outside a report turn.
- **Copilot:** a tool call that finished with the error code `denied` or `rejected`, outside a report turn.
- **Reading it:** the denial count is a guard count, not a rate. A denied or refused call is also a failed tool call when the CLI marks it unsuccessful, so it is part of Tool failures.
- **Not a denial (Copilot):** an approval of any kind (a `permission.completed` result kind that starts with `approved`), and a request cancelled by a user abort: the open request is completed as `cancelled` and the tool call never finishes, so it has no error code.
- **Who decided (Copilot):** each counted denial is attributed through the `permission.completed` event with the same tool call id, when that event has a denial result kind (`denied-by-rules`, `denied-interactively-by-user`, `denied-no-approval-rule-and-could-not-request-from-user`, `denied-by-content-exclusion-policy`, `denied-by-permission-request-hook`). When a tool call has more than one such event, the last one decides, including a last one without a decision source (which makes it not recorded). **By a person:** Copilot recorded the decision as a person's (`decisionSource` `human_response`). **Automatic:** Copilot recorded any other source (a host policy, the unattended fallback, an assisted-approval judge or a hook). **Not recorded:** Copilot's log does not say who decided for that call: there is no such event, the event's kind is not a denial (approved, cancelled, or a kind not in the list above), or the event has no kind or no decision source. The three parts add up to the denial count. The split never adds a denial: a permission event whose tool call did not finish with `denied` or `rejected` is not counted.
- **Who decided (Claude):** not available. The Claude transcripts record a decision source on tool results, but a person's refusal was seen only twice, in one session, and a refusal recorded through a tool denial kind has no source. The split is `null` and the interface says "not available for this CLI".
- **Limit:** `permission.completed` is read only to attribute a counted denial, and only three of its fields: the tool call id, the result kind and the decision source (an enum such as `human_response` or `host_policy`). No other field is used, kept or logged (no feedback text, path, message or rule): the line is parsed whole in memory and discarded, as for every event the reader reads. Only the three counts are kept, in memory. A permission event does not count as session activity: it never moves the start, last activity, end or duration. `permission.requested` is never parsed. Permission events exist only in some Copilot sessions (in 24 of 106 sessions in the owner's own history, spread across the versions seen), so denials in the other sessions are "not recorded". `decisionSource` is experimental in the Copilot SDK: if it changes, the split shifts to "not recorded"; the count does not change. The denial count itself still comes from the error code, so a refusal that a Copilot version records only in a permission event is not counted, without any signal.
- **Availability:** the Guards figures on the Sessions page and the session detail. The split by who decided is in the session detail, on Overview (the "Permission denials" tile, as a summary) and on Usage (the Guards card, as a table). Both show the same figure.

### Input tokens

- **Meaning:** the input tokens that were not served from or written to the cache ("input (uncached)"). Cache read and cache write are separate figures, and the total is input, output, cache read and cache write.
- **Claude:** the reported `input_tokens`, which Anthropic documents as separate from the cache read and cache creation counts (total input is the sum of the three).
- **Copilot:** the reported `inputTokens` minus the cache read and the cache write tokens, never below 0. The Copilot SDK documents the input count of an `assistant.usage` event as including both cache counts.
- **Limit:** the session files record Copilot usage in `session.usage_record` and `session.shutdown` events. They are assumed to follow the same rule as the SDK event by analogy; this is not proven from the file format.
