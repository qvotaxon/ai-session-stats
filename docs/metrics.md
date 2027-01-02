# Metrics

This page defines every figure that Home and the MSDC harness page show, and the session counts the readers produce (user turns, assistant turns, interruptions, permission denials and input tokens), and the usage metrics over time that the snapshot store feeds (see "Usage metrics over time"), and the developer-insights metrics (see "Developer insights"): what it means, how it is computed, and its threshold, or an explicit statement that none applies. The UI follows this page and nothing else: a colour, a badge or a comparison that is not defined here does not exist. The design rules for showing them are in [design-system/components.md](design-system/components.md) (KPI tile, Meter) and [design-system/patterns.md](design-system/patterns.md#honest-metrics).

## Rules for every metric

- **The thresholds are observation-based.** They come from the owner's own per-version history, not from a benchmark. They are revisited when more data exists. Until then they are a prompt to look, not a verdict.
- **Colour is never the only signal.** A figure always shows its number or text. A status is always a badge with an icon and text, or text next to a meter, never a colour on its own. The meter's colour repeats the text beside it.
- **Own data only.** Every figure is about the running user's own sessions (ADR-0017), except the Claude allowance, which Claude Code reports for the running user. There is no comparison with other people.
- **A small sample gets no colour.** A failure rate is judged only with at least 100 tool calls or 100 hook runs. Below that the page shows the figures and says "too little data" where there is room, and no status.
- **Owner decision (session): thresholds decide on the value as shown, so 4.95 to 4.99% warns, 1.95 to 1.99% warns, and 25.04% remaining counts as 25.0%.** A percentage is shown with one decimal, and the threshold is compared with that shown value, so a figure and its status always agree.
- **One rounding rule, half up, in whole numbers.** A failure rate is held in tenths of a percent, `round(1000 x failures / total)`, rounded half up in integer arithmetic, so every midpoint behaves the same: 4.95% is 5% and warns, 4.945% is 4.9% and does not, 1.95% is 2% and warns, 1.945% is 1.9% and does not. An allowance is a reported used percentage: it is read to hundredths, subtracted from 100% in whole hundredths, clamped to 0 to 100% and rounded half up to tenths, so 24.95% remaining is 25% (warning), 25.05% is 25.1% (no status), 9.95% is 10% (destructive) and 10.05% is 10.1% (warning).
- **One display format.** Every percentage, on Home and on the Harness page, has one decimal where it needs one and no trailing ".0": "5%", "5.4%", "24.9%", "0%". The text and the threshold decision come from the same function, so they cannot drift apart.
- **Only these comparisons exist, each against your own data:**
  - Sessions active against the 7 days before.
  - In "Developer insights": a figure for the last complete period against your own median of the periods before it (Working style).
  - In "Developer insights": a repository against your own median across your repositories (the repository friction label).

  A figure is never compared with another person (ADR-0017), and never across Claude and Copilot. Every comparison names its basis ("vs your median", "last 30 days") and the sample it rests on. In "Developer insights", a comparison is shown as a signed difference with its basis and has no status colour, badge or "better" or "worse" word, because none of those figures has a better direction (owner decision of 2026-12-20, #503); the repository friction label is the one exception, at warning level at most. Below the metric's minimum it says "too little data" with what is missing, and shows no colour, as "Honest metrics" in design-system/patterns.md says. In "Developer insights", a period comparison compares the value of the last complete ISO week with the median of at least 4 earlier weeks with data in the selected range; the ISO week in progress is not compared (owner decision of 2026-12-20, #373). A week with data is a week that meets the metric's minimum. No other figure is compared with a past period. A failure percentage is a share of a total, not a comparison with a past period.
- **No red for the failure rates.** The failure rates have a warning level only. Red (destructive) is used only for the allowance.
- **Every info dialog ends with the privacy sentence for the figure's data source.** For figures from your own transcripts it reads: Session Insights calculates these figures on this machine, from your own transcripts only. Session Insights does not send them anywhere. For figures from the stored usage history (owner decision of 2026-12-22, #70) it reads: Session Insights calculates these figures on this computer, from the usage history it keeps about your own sessions. Session Insights does not send them anywhere. For the Claude allowance (owner decision of 2027-01-02, #556) it reads: Session Insights calculates these figures on this computer, from the usage limits that Claude Code reports through its status line. Session Insights does not send them anywhere.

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
| Hook runs and hook failures | Session detail (Overview tile, Usage Hooks by type chart) | none |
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
- **Computation:** remaining % = 100 - the used percentage that Claude Code reports for that window, clamped to 0 to 100 and rounded as described under "One rounding rule". A window shows its reset time when Claude Code reports one. A "Stale" badge shows when the last report is more than 15 minutes old.
- **Threshold:** warning at 25% remaining or less, destructive (red) at 10% remaining or less. The meter takes the warning or destructive colour, and the page shows a badge ("Low" at 25% or less, "Very low" at 10% or less) and the percentage as text. The meter's accessible value text includes the state.

### Sessions active, info dialog

**Title:** Sessions active

**Lead:** How many sessions had their last activity in the last 7 days, next to the number whose last activity fell in the 7 days before.

**Use it to**
- See how many recent sessions there are to look back at.
- Check that Session Insights picks up your latest sessions.

**What the terms mean**
- **Session:** one session of Claude Code or Copilot CLI, with its own transcript.
- **Last activity:** the latest activity that the session's transcript records.
- **Lower bound:** the real number is the same or higher.

**About the data**
- Claude Code and Copilot CLI sessions are counted together.
- A session counts once, by its last activity only.
- Sessions that Session Insights started itself, for a report or a skill analysis, are not counted.

**Reading the figures**
- A session that was active in both periods counts only in the last 7 days, so the figure for the 7 days before is a lower bound.
- A count says nothing about when or how long someone works. More is not better and fewer is not worse.

**How it is calculated**
- The last 7 days end at the time of the snapshot, which is shown at the bottom of Home.
- The 7 days before end where the last 7 days begin, so the two periods do not overlap.
- Formula: `sessions active = sessions with their last activity in the last 7 days`

### Sessions indexed, info dialog

**Title:** Sessions indexed

**Lead:** How many sessions Session Insights has found and read.

**Use it to**
- See how many sessions the totals on Home rest on.
- Check that Session Insights finds your Claude Code and Copilot CLI sessions.

**What the terms mean**
- **Session:** one session of Claude Code or Copilot CLI, with its own transcript.
- **Indexed:** Session Insights has read the session's transcript and uses it for its figures.
- **All indexed history:** every session whose transcript still exists.

**About the data**
- Claude Code and Copilot CLI sessions are counted together.
- A resumed or forked session that gets a new id counts as a session of its own.
- A session whose transcript was deleted is not counted.
- Sessions that Session Insights started itself, for a report or a skill analysis, are not counted.

**Reading the figures**
- The figure can go down. Claude Code deletes older transcripts by itself, by default after 30 days. It can keep sessions from Claude Desktop longer.
- A count is neither good nor bad.

**How it is calculated**
- Session Insights reads the transcripts each time it starts, and new or changed ones while it runs.
- Formula: `sessions indexed = Claude Code sessions + Copilot CLI sessions`

### Tokens recorded, info dialog

**Title:** Tokens recorded

**Lead:** How many tokens all indexed sessions used together.

**Use it to**
- See how much token use the indexed sessions add up to.
- Put the tokens of one session next to the total.

**Callout:** This is not a balance. It does not show how much of a limit is left.

**What the terms mean**
- **Token:** a small piece of text that a model reads or writes.
- **Input tokens:** tokens sent to the model that were neither read from nor written to the cache.
- **Output tokens:** tokens the model wrote, reasoning included.
- **Cache read and cache write:** tokens served from the prompt cache, and tokens stored in it.

**About the data**
- Claude Code and Copilot CLI sessions are added up.
- Tokens of subagents are included.
- Tokens that a Session Insights report used are not included.
- Only sessions whose transcript still exists are included.
- A resumed or forked session can hold copies of earlier activity. Those copies count again.

**Reading the figures**
- The total adds up different types of tokens, so it says nothing about cost.
- Claude Code and Copilot CLI count input differently, so the total is a mix of two ways of counting.
- A total is neither good nor bad.

**How it is calculated**
- For Claude Code, a message that one session holds more than once counts once in that session.
- For Copilot CLI, the totals that it records when a session closes are used, plus the use recorded after that.
- Formula: `tokens recorded = input + output + cache read + cache write`

### Tool failures, info dialog

**Title:** Tool failures

**Lead:** How many tool calls failed, and what share of all tool calls that is.

**Use it to**
- Notice when tool calls fail often enough to be worth a closer look.
- Decide whether to look for a cause in the setup, a repository or a tool.

**Callout:** Some failures are normal. A refused call and a command that ends with an error both count.

**What the terms mean**
- **Tool call:** one use of a tool by an agent, such as running a command or editing a file.
- **Failed:** the CLI marks the call unsuccessful. This includes calls that a permission refused.
- **Failure rate:** failed tool calls out of all tool calls.
- **Too little data:** fewer than 100 tool calls, so the tile shows no rate and no warning.

**About the data**
- Claude Code and Copilot CLI calls are added up.
- Tool calls of subagents are included.
- Tool calls of a Session Insights report are not included.
- Only sessions whose transcript still exists are included.
- A resumed or forked session can hold copies of earlier activity. Those copies count again.

**Reading the figures**
- From 5% the tile shows a warning. It is a prompt to look, not a verdict.
- The rate says how often calls failed, not why.
- It covers all indexed history, so a recent change shows only slowly.
- Claude Code and Copilot CLI mark failure differently, so the rate is a mix of two ways of counting.

**How it is calculated**
- The rate is shown with at most one decimal, and the warning looks at the rate as shown.
- Formula: `failure rate = failed tool calls ÷ all tool calls`

### Claude allowance, info dialog

**Title:** Claude allowance

**Lead:** How much of your Claude subscription limits is left, as Claude Code reports it.

**Use it to**
- See how much is left before you start a large task.
- Decide whether to start now or after the reset.

**What the terms mean**
- **5-hour limit and 7-day limit:** the two usage limits that Claude Code reports, each for its own period.
- **Remaining:** the share of a limit that is not used yet.
- **Resets:** the time at which Claude Code says the limit starts again.
- **Stale:** the last report is more than 15 minutes old.

**About the data**
- The figures come from Claude Code's status line, not from your transcripts. They are there only when the status line runs the Session Insights script.
- Claude Code gives the status line more than these limits. The script uses only the limits.
- Session Insights keeps only the latest percentages, reset times and update time, in its data folder. If that folder is synchronised or on a network, that is where they are kept.
- Each report replaces the one before. A report without limits does that too, so the card can be empty until Claude Code reports them again.
- A limit that Claude Code does not report is not shown.
- Copilot limits are not shown.

**Reading the figures**
- The meter shows what is left, not what is used.
- At 25% or less it says "Low", at 10% or less "Very low".
- The figures change only when Claude Code updates its status line, so an old report can differ from the real limit.

**How it is calculated**
- Claude Code reports the share that is used. Session Insights subtracts it from 100% and rounds to one decimal.
- Session Insights does not estimate the limits from your tokens.
- Formula: `remaining = 100% - used`

### Recently active sessions, info dialog

**Title:** Recently active sessions

**Lead:** The tokens, tool calls and last activity of the three sessions that were active last.

**Use it to**
- Find the session to continue with.
- See how many tokens and tool calls a recent session has used so far.

**What the terms mean**
- **Lifetime tokens:** all tokens of the whole session, not of a period.
- **Tool calls:** how many times an agent used a tool in the session.
- **Last activity:** the latest activity that the session's transcript records.

**About the data**
- Tokens and tool calls of subagents are included.
- Tokens and tool calls of a Session Insights report are not included.
- A resumed or forked session can hold copies of earlier activity. Those copies count again.
- Sessions that Session Insights started itself, for a report or a skill analysis, are not listed.

**Reading the figures**
- Lifetime tokens add up every request, so they are not the size of the current context.
- Claude Code and Copilot CLI count input differently, so compare tokens within one CLI.
- None of the three figures is good or bad.

**How it is calculated**
- Sessions are sorted by their last activity, and the first three are shown.
- Formula: `lifetime tokens = input + output + cache read + cache write`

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

- **Meaning:** how many recorded hook runs failed, and what share of all recorded hook runs that is, all indexed history, whether or not a harness version is attributed. What counts as failed is defined in [Hook runs and hook failures](#hook-runs-and-hook-failures); a Claude hook recorded as blocking an action or stopping the turn is not counted as failed. Claude may not record every hook run, so the rate is a share of the recorded runs and can be higher than the real one.
- **Computation:** failures = the sum of failed hook runs of every indexed session (`HookFailures`); runs = the sum of all recorded hook runs (`Hooks`); rate = failures / runs. Home does not show hooks.
- **Threshold:** warning from 2% (the rate as shown is 2% or more), only with at least 100 hook runs. No red. Below 100 runs the line says "too little data for a verdict" and shows no status. Observed baseline: 0.9% (8 of 903), 0.0% (0 of 411), 0.0% (0 of 123), about 0.6% overall. The baseline was counted with Claude blocks as failures, so without them it is an upper bound.
- **Status:** a warning badge "Warning: 2% or more" with an icon.

### Per-version table

Rows are separated by provider, harness version and recorded CLI version.

- **Sessions:** the distinct sessions that have an observation of that version. A session that spans an update counts in more than one row, so the rows can overlap. Threshold: none.
- **Usage:** how often the harness version of the row was started, as "N starts" (`activations`). A start is one session start, not one session: a Claude session that starts, resumes and is compacted has three. Starts are split by evidence: those read from the `msdc-harness-version:` line (`contractActivations`) and those read from the install path only (`hookPathActivations`). Only the second kind is "inferred", and it shows as "(N inferred)". The two kinds add up to the starts. Copilot skill calls that name the version show next to the starts, as "N skill calls" (`directInvocations`); a row with only skill calls shows only those. A skill call is not a start. Threshold: none.
- **Tool failures:** failures / calls of the activity attributed to that version, as "failures / calls (rate)". Threshold: the same as Home's tool failures, warning from 5% with at least 100 tool calls in that row, no red. A row that is warned shows the text inside a warning badge with an icon. "Not attributed" shows when the row has no calls, for example a row that only holds Copilot skill invocations. A Copilot `sessionStart` hook that prints the version line starts a version window, and main-session tool calls and hooks are attributed to it; skill invocations carry their own version but start no window, and subagent activity is not attributed.
- **Hook failures:** the same, for hook runs: warning from 2% with at least 100 hook runs in that row, no red.

The info button after the card title explains the Tool failures and Hook failures columns ("Version evidence and session health, info dialog").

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
- **Failure rate:** failed tool calls, or failed hook runs, out of all of them tied to that version. A Claude hook recorded as blocking an action or stopping the turn is not counted as failed.
- **Session evidence:** sessions that name a harness version, out of all your sessions.
- **Health-event attribution:** tool calls and hook runs tied to a version, out of all of them.
- **Not attributed:** no tool call, or in the Hook failures column no hook run, is tied to the version of this row.

**About the data**
- Tool calls and hooks of subagents are never tied to a version.
- Copilot skill calls name a version but start nothing, so no activity is tied to them.
- Activity before the first start of a session, or at the same moment as a start, is not tied to a version.
- A start that printed nothing from the harness is not counted and changes nothing.
- When the version line and the install folder disagree, or the folder names more than one version, that start's version is unknown, and so is everything until the next start.
- If any start in a session has no time recorded, nothing in that session is tied to a version.

**Reading the figures**
- A session that spans a harness update appears in more than one row, so rows can overlap.
- From 5% of tool calls or 2% of hook runs, a row gets a warning. It is a prompt to look, not a verdict.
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

### Session evidence, info dialog

**Title:** Session evidence

**Lead:** How many of all indexed sessions name a harness version.

**Use it to**
- Judge how much of your history the version table covers.
- Understand why a session is not in the table.

**What the terms mean**
- **Harness version:** the version of the MSDC harness plugin that was loaded in the session.
- **Names a version:** the transcript shows the version, in the harness's start-up output, in the folder it is installed in, or in a Copilot skill call.

**About the data**
- Claude Code and Copilot CLI sessions are counted together.
- A session counts once, however many versions it names.
- A resumed or forked session that gets a new id counts as a session of its own.
- A start whose version is unknown does not count.
- Sessions that ran without the harness are part of the total.

**Reading the figures**
- This is a coverage figure, not a quality figure.
- A session that names no version can still have used the harness.

**How it is calculated**
- The first number is the sessions that name a version at least once. The second is all indexed sessions.
- Formula: `session evidence = sessions that name a harness version ÷ all indexed sessions`

### Health-event attribution, info dialog

**Title:** Health-event attribution

**Lead:** How many tool calls and hook runs could be tied to a harness version.

**Use it to**
- Judge how much activity the failure rates in the table rest on.
- See how much activity is in no row of the table.

**What the terms mean**
- **Health event:** a tool call or a hook run.
- **Tied to a version:** a tool call or hook that began after a start counts for that start's version, until the next start.
- **Start:** a moment the harness was loaded and reported its version.
- **Unattributed:** tied to no version.

**About the data**
- Tool calls and hooks of subagents are in the total, but are never tied to a version.
- Activity of sessions without the harness is in the total too.
- Activity before the first start of a session, or at the same moment as a start, is not tied to a version.
- Activity after a start whose version is unknown is not tied to a version, until the next start.
- Copilot skill calls name a version but start nothing, so no activity is tied to them.
- If any start in a session has no time recorded, nothing in that session is tied to a version.
- A tool call without a recorded start time, or a Claude hook without a recorded duration, is not tied to a version.
- A resumed or forked session can hold copies of earlier activity. Those copies count again.

**Reading the figures**
- This is a coverage figure, not a quality figure.
- It can stay well below the total when subagents do much of the work.

**How it is calculated**
- The first number is the tool calls and hook runs tied to a version. The second is all of them, in all indexed sessions.
- Formula: `unattributed = all tool calls and hook runs - those tied to a version`

### Hook failures, info dialog

**Title:** Hook failures

**Lead:** How many recorded hook runs failed, and what share of all recorded hook runs that is.

**Use it to**
- Notice when hooks fail often enough to be worth a closer look.
- Include the hook runs that are in no row of the table.

**What the terms mean**
- **Hook run:** one run of a command that the CLI starts by itself at a set moment, because the setup or a plugin asks for it.
- **Failed:** the CLI recorded the run as unsuccessful. For Claude this includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn.
- **Failure rate:** failed hook runs out of all recorded hook runs.

**About the data**
- All hooks count, not only those of the MSDC harness, whether or not a harness version is known.
- Claude Code and Copilot CLI hook runs are added up.
- Hook runs of subagents are included.
- Hook runs of a Session Insights report are not included.
- A resumed or forked session can hold copies of earlier activity. Those copies count again.

**Reading the figures**
- From 2% the line shows a warning, and only with at least 100 hook runs. It is a prompt to look, not a verdict.
- Claude Code may not record every hook run, so the rate can be higher than the real one.
- The rate says how often hooks failed, not why.
- Claude Code and Copilot CLI record failure differently, so the rate is a mix of two ways of counting.

**How it is calculated**
- The rate is shown with at most one decimal, and the warning looks at the rate as shown.
- Formula: `failure rate = failed hook runs ÷ all recorded hook runs`

### Sessions per version, info dialog

**Title:** Sessions per version

**Lead:** How many different sessions named the harness version of this row.

**Use it to**
- Judge how many sessions a row rests on.
- See which harness versions and CLI versions your sessions ran with.

**What the terms mean**
- **Row:** one combination of CLI, harness version and CLI version.
- **Names a version:** the transcript shows the version, in the harness's start-up output, in the folder it is installed in, or in a Copilot skill call.

**About the data**
- A session counts once in a row, however many starts it has there.
- A resumed or forked session that gets a new id counts as a session of its own.
- A Copilot session in which only a skill call names the version counts too.
- A session that names no version is in no row.

**Reading the figures**
- A session that spans an update of the harness or the CLI counts in more than one row, so the rows can add up to more than all sessions.
- Usage can be higher than Sessions, because one session can have several starts.

**How it is calculated**
- For each row, the different sessions that named that harness version under that CLI version are counted.
- Formula: `sessions = different sessions that named this harness version and CLI version`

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
- **Availability:** API only (`turns.interruptions`, and as an event in `/sessions/{id}/prompts`). No screen shows it.

### Permission denials

- **Meaning:** how many tool calls were refused when the CLI asked for permission.
- **Claude:** a user row that carries a permission decision other than accept, or a tool denial kind, outside a report turn. A row that occurs in more than one transcript file of the session (the same row uuid) counts once, on the first file in read order (the main transcript first, then the subagent transcripts by name); a row without a uuid counts each time.
- **Copilot:** a tool call that finished with the error code `denied` or `rejected`, outside a report turn.
- **Reading it:** the denial count is a guard count, not a rate. A denied or refused call is also a failed tool call when the CLI marks it unsuccessful, so it is part of Tool failures.
- **Not a denial (Copilot):** an approval of any kind (a `permission.completed` result kind that starts with `approved`), and a request cancelled by a user abort: the open request is completed as `cancelled` and the tool call never finishes, so it has no error code.
- **Who decided (Copilot):** each counted denial is attributed through the `permission.completed` event with the same tool call id, when that event has a denial result kind (`denied-by-rules`, `denied-interactively-by-user`, `denied-no-approval-rule-and-could-not-request-from-user`, `denied-by-content-exclusion-policy`, `denied-by-permission-request-hook`). When a tool call has more than one such event, the last one decides, including a last one without a decision source (which makes it not recorded). **By a person:** Copilot recorded the decision as a person's (`decisionSource` `human_response`). **Automatic:** Copilot recorded any other source (a host policy, the unattended fallback, an assisted-approval judge or a hook). **Not recorded:** Copilot's log does not say who decided for that call: there is no such event, the event's kind is not a denial (approved, cancelled, or a kind not in the list above), or the event has no kind or no decision source. The three parts add up to the denial count. The split never adds a denial: a permission event whose tool call did not finish with `denied` or `rejected` is not counted.
- **Who decided (Claude):** not available. The Claude transcripts record a decision source on tool results, but a person's refusal was seen only twice, in one session, and a refusal recorded through a tool denial kind has no source. The split is `null` and the interface says "not available for this CLI".
- **Limit:** `permission.completed` is read to attribute a counted denial, using only three of its fields: the tool call id, the result kind and the decision source (an enum such as `human_response` or `host_policy`), and, for blocked time, its `requestId` and timestamp, for every result kind; the request id, result kind and decision source also serve the count of permission waits. Of `permission.requested`, only the `requestId` and the timestamp are used, for blocked time (see Developer insights, Blocked time per prompt). No other field of either event is used, kept or logged (no feedback text, path, message, rule or `data.permissionRequest`): the line is parsed whole in memory and discarded, as for every event the reader reads. For denials only the three counts are kept, in memory; for blocked time only the per-prompt count of permission waits (metric 3) is kept; the duration is computed at read time from the session's transcript and is not kept. A permission event does not count as session activity: it never moves the start, last activity, end or duration. Permission events exist only in some Copilot sessions (in 24 of 106 sessions in the owner's own history, spread across the versions seen), so denials in the other sessions are "not recorded". `decisionSource` is experimental in the Copilot SDK: if it changes, the split shifts to "not recorded"; the count does not change. The denial count itself still comes from the error code, so a refusal that a Copilot version records only in a permission event is not counted, without any signal.
- **Availability:** the Guards figures on the Sessions page and the session detail. The split by who decided is in the session detail, on Overview (the "Permission denials" tile, as a summary) and on Usage (the Guards card, as a table). Both show the same figure.

### Hook runs and hook failures

- **Meaning:** how many hook runs the CLI recorded in the session, and how many of them failed. A hook is a command that the CLI runs by itself at a set moment, because the setup or a plugin asks for it.
- **Claude:** each hook attachment row of one of six types is one run, outside a report turn: `hook_success`, `hook_blocking_error`, `hook_stopped_continuation`, `hook_non_blocking_error`, `hook_error_during_execution` or `hook_cancelled`. Other hook rows, such as `hook_additional_context`, are not runs. It is failed when it is a `hook_success` row with an exit code other than 0, or a `hook_non_blocking_error`, `hook_error_during_execution` or `hook_cancelled` row. A `hook_blocking_error` or `hook_stopped_continuation` row is a run that is not failed: the hook blocked an action or stopped the turn. Claude may not record every hook run.
- **Copilot:** each `hook.end` event outside a report turn is one run, failed when its `success` is `false`.
- **Blocks:** a run that blocked stays visible under Guards as "Blocked by hook". For Claude, the summary that follows Stop hooks can add a guard but is not a run, so Guards can show more blocks than there are hook runs. A tool call that a hook blocked can count as a failed tool call and as a permission denial.
- **Availability:** the Hooks tile on the session's Overview tab, and the "Hooks by type" chart on its Usage tab, as "Not failed" and "Failed".

### Input tokens

- **Meaning:** the input tokens that were not served from or written to the cache ("input (uncached)"). Cache read and cache write are separate figures, and the total is input, output, cache read and cache write.
- **Claude:** the reported `input_tokens`, which Anthropic documents as separate from the cache read and cache creation counts (total input is the sum of the three).
- **Copilot:** the reported `inputTokens` minus the cache read and the cache write tokens, never below 0. The Copilot SDK documents the input count of an `assistant.usage` event as including both cache counts.
- **Limit:** the session files record Copilot usage in `session.usage_record` and `session.shutdown` events. They are assumed to follow the same rule as the SDK event by analogy; this is not proven from the file format.

## Usage metrics over time

These metrics describe how the running user uses AI over weeks and months, from the snapshot store (ADR-0008, as ADR-0021 amends it). The Trends page shows them (#70, #640). It, and the trend pages of #72, build on this section and show nothing that is not defined here. They exist so that the user can see how they use AI and the harness. They never measure the developer's performance or output, and none of them is a target (see "Anti-gaming" below).

### Scope and rules for these metrics

- **Consent first (owner decisions of 2026-12-19; these are the owner's choices, not legal conclusions).** Every metric stored for this section exists only for a user who consented. There are two in-app consents, each opt-in, default off, asked clearly at first start and separate from each other: (1) "keep usage history", which covers all the core metrics here; (2) "keep names of subagents, skills and plugins", which covers only the name fields. Without consent (1) nothing is stored, the app stays fully usable, and the back-fill reads old transcripts only after the consent is given. Withdrawing it stops writing and deletes what it covered. Without consent (2) only counts are stored. There is no fallback to legitimate interest. For the metric contributions defined on this page, this replaces the legitimate-interest basis that ADR-0021 (item 8) chose for the core metrics, once recorded. Per-prompt, per-session and derived records are not stored until the ADR-0021 amendment gives them a lawful basis. The ADR-0021 amendment of #543 defines the two consents (`usage-history` and `agent-names`), and the ADR-0008 amendments of #544 and #562 define what the store keeps. No human privacy review has taken place, and this page does not claim the basis is sufficient. This page edits no ADR.
- **What the consent texts must say (requirements for the consent screens of #69, not UI copy).** The text of both consents says plainly that: (1) where the files are kept (the user's own user folder or the folder they configured), and what a synchronised folder or a network location means for that; (2) Session Insights itself never sends the sessions or these files anywhere (for a network location it writes the files there and sends them nowhere else), its makers do not receive them, there is no online storage, and session data goes to the user's own AI tool only when they start a report or analysis; (3) it holds figures about their own sessions only: counts, token figures, dates, model names, a session id and a hashed project id, and never prompts, answers, file contents or paths (the names consent says it additionally holds the names of subagents, skills and plugins); (4) they can turn it off at any time and delete everything with one action. Whether the history consent also covers the per-prompt, per-session and derived records of ADR-0021 (item 8) is for the ADR-0021 amendment to state.
- **Declining.** Declining gets the same prominence and weight as accepting. There is no nagging, nothing is on by default, and the app works fully without consent.
- **Every claim in a consent text must be true and testable.** #69 needs a test or check that the store and its writer make no network call. The wording is "Session Insights itself never sends your sessions or these files anywhere" (for a network location, "sends these files nowhere else"), not "the app never connects", because the app has an update check. The consent text must not say the metric data is encrypted: ADR-0008 and ADR-0021 keep the metric month files as plain, readable JSON-lines, and only free text the user writes is encrypted (DPAPI, ADR-0021). Encryption of the metric files is not decided and is not part of #69 unless the owner decides so.
- **Per user, on the user's machine.** Every metric here is per user. It is computed from the running user's own sessions (ADR-0017), from rows that the app keeps in the user's own data root. Session Insights does not send these rows anywhere, and nothing is compared with another person.
- **No team data and no delivered work.** No metric uses team data, Azure DevOps data (work items, story points, sprints) or any measure of delivered work (pull request counts included). Owner decision of 2026-12-18. ADR-0008 mentions cost next to delivered work for #77; that is outside this section and this section does not use it.
- **Tokens first, money second.** Tokens are the primary efficiency measure. Money is at most a labelled estimate (see [Cost](#cost)).
- **Contributions, not totals.** The store keeps metric contributions (ADR-0008). Every figure below is a sum over contribution rows, each row counted once, grouped by `day` (a local date), `source`, `model`, `projectHash` or `harnessUsed`. A session count is the number of distinct `sessionId` values over the rows in range; it is not stored. A session-total row (a Copilot total reported at shutdown, dated on the session's start day) counts for the number of sessions and is never added to the other rows of its session.
- **Granularity.** The stored grain is the contribution, assigned to a day. A series is shown per week only, never per day (owner decision of 2026-12-22: daily counts come close to showing when someone works, ADR-0029); a week is an ISO 8601 week (Monday to Sunday, by the local `day`). A session that spans a week boundary has rows in both, so a per-week figure about a session covers only the part of the session inside that week.
- **The week in progress.** On the trend page a selected range is made of whole ISO weeks: it starts on a Monday and runs to today. A week is complete when all seven of its days are in the selected range and its Sunday is before today. The ISO week that holds today is in progress: it is not drawn as a point of a chart, and the table of figures lists it as "This week so far". It has no difference, colour or projection to a full week. A week without stored rows is a gap in a chart, never a point at 0, because it can also mean that nothing was stored. The table of figures keeps such a week and says "No stored sessions".
- **Per-project views split visibly when the salt is lost.** Every metric below can be filtered or grouped by project through `projectHash`. The salt is not recoverable. It is kept in `snapshots/salt.json`; a Clear keeps it, and withdrawing `usage-history` deletes it. After a loss, or after a withdrawal and a new permission, the same project has a new `projectHash` under a new `saltId`. A per-project series then shows a labelled break at that point ("history before this point belongs to an earlier salt") and never joins the two parts into one series or reads the older part as zero. Figures that are not grouped by project are not affected.
- **Claude and Copilot are kept apart.** Every series is per `source`. A figure that adds the two sources together is never shown, because none of these metrics is comparable across the two CLIs (see the Comparable line of each metric).
- **Not available is not zero.** A field that a source does not provide is "not available". It is stored as null (or absent), shown as "not available", and left out of every sum, rate and share. A rate whose denominator is 0 is "not available", not 0%.
- **Small samples.** A rate or share is always shown with the count behind it. The three rates of this section, the tool failure rate, the permission-denial rate (both over tool calls) and the hook failure rate (over hook runs), are shown as a percentage only with at least 100 tool calls or 100 hook runs in the period. Below that the page shows the two counts without a percentage and says "too little data", the label of the rule in "Rules for every metric". This is a rule about whether a percentage is shown, not a status: no status, colour, badge or threshold is defined for any metric in this section. Shares of tokens and sessions (model usage, cache-read share, subagent, agent and skill usage, harness-in-effect) have no minimum; they show "n of m sessions" or the token counts next to the percentage. A badge, a threshold or a comparison that is not written here does not exist.
- **No comparison with an earlier period.** A week series here is a list of values per period. It defines no change against an earlier period, so the rule "Only these comparisons exist" under "Rules for every metric" still holds.
- **History starts when the store starts.** The store is filled by a back-fill of the transcripts that still exist, then by every later read. Claude Code deletes transcripts after `cleanupPeriodDays` (30 days by default), so a field that the store does not keep from the start cannot be computed later for sessions that were pruned in between. For Copilot the retention of its session state could not be determined (inventory, "Open items"), so the depth of its back-fill is unknown.

### What the store keeps

The ADR-0008 amendments of #544 and #562, and the amendments after them, decide this. It applies to every metric of this section.

- **Consent names.** The two permissions are recorded as `usage-history` (the figures) and `agent-names` (the names). The names are kept only while both are given.
- **Slices.** A contribution row is a slice: one source, session, transcript file, day and model. A session's main transcript and each subagent transcript are separate files.
- **Stored fields.** A row holds `contributionId`, `source`, `sessionId`, `day`, `model`, the session-total kind on a total row, the five token fields, `toolCalls`, `toolFailures`, `skillInvocations`, `subagentInvocations`, `hooks`, `hookFailures`, `projectHash`, `saltId`, `harnessUsed` (yes or no) and `schemaVersion`. Since #728 it holds no cost figure or cost label, no CLI version, no harness version or kind of evidence, no user, assistant or subagent turns, no permission denials and no read kind.
- **Modelless slices.** A count from an event that names no model (a hook run; for Copilot CLI every event except `session.usage_record`) is on the slice of that session, file and day whose `model` is null. No count is given to a model its event does not name. A user turn or a permission denial adds no stored counter, but still creates the row of its day, so that a session with nothing else still counts. A Claude subagent transcript that no `Agent` or `Task` call matches is counted on the modelless slice of the main transcript.
- **Session totals.** Copilot CLI's totals per session are rows of their own, of the kind `model:<model>` only: model and day, no figures. They are never added to the other rows of their session. When Copilot CLI reported premium requests or usage units in a session, the session started at or after the last Clear and it has no other row on its start day, one row without a model is written on that day with every measure empty, so that the session still counts.
- **Nothing is counted twice within one session.** A message, tool call or tool result that occurs in two files of one session is counted once.
- **A resumed or forked session counts its copied turns again.** It has a new session id and copies of earlier rows, and the store cannot tell that they are the same. This is a known limit.
- **No harness version is stored** (since #728). A row says only whether the harness was in use: for Claude Code yes for the activation row and for an event inside a version window, for Copilot CLI yes when the event itself shows the harness. A view per harness version needs new storage and a new question first.
- **Held sessions.** A held session gets nothing written, and its stored rows stay. The count that Settings shows covers two cases: a transcript file that the store holds is no longer read (for example it was removed), so its figures cannot be separated from the others without counting some twice; and a session id found in more than one project folder, while a read does not reproduce what is stored. Two further cases hold a session without being counted: an incomplete read that would lower a stored value, and stored names that would be removed while `agent-names` is not given. The count is kept in memory, never stored, and is shown only above zero.
- **Paused while a store file cannot be read.** When the month index or the write journal cannot be read, the store writes and deletes nothing by itself, Settings says so, and no trend figures are shown. Settings still shows what is stored, and Export, Clear and withdrawing stay available.
- **What a Clear drops besides the earlier usage.** A message that was in progress at the moment of the Clear, as a whole; usage from rows that record no time; the count of subagent transcripts without a matching call, in a session that started before the Clear; and the session totals of a Copilot CLI session that started before the Clear.
- **Figures after a Clear can be too low.** For the reason above, figures for a session or day around a Clear can be lower than what was used (ADR-0008, "After a Clear").

| Metric | Unit | Granularity | Comparable across Claude and Copilot |
|---|---|---|---|
| [Sessions per week](#sessions-per-week) | sessions | week | no |
| [Tokens per session](#tokens-per-session) | tokens | session, per period | no |
| [Tokens by type over time](#tokens-by-type-over-time) | tokens | week | no |
| [Model usage over time](#model-usage-over-time) | % of tokens, % of sessions | week | no |
| [Cache-read share](#cache-read-share) | % | week | no |
| [Tool failure rate](#tool-failure-rate) | % | week | no |
| [Hook failure rate](#hook-failure-rate) | % | week | no |
| [Permission-denial rate](#permission-denial-rate) | % | week | no |
| [Turns per session](#turns-per-session) | turns | session, per period | no |
| [Subagent, agent and skill usage over time](#subagent-agent-and-skill-usage-over-time) | invocations, % of sessions | week | no |
| [Usage by name](#usage-by-name) | invocations, sessions | selected range | no |
| [Harness-in-effect share](#harness-in-effect-share) | % of sessions | week | no |
| [Cost](#cost) | USD, premium requests, nano-AIU (never summed) | week | no |

Sources below refer to the sections of [the data inventory](investigations/ai-usage-data-inventory.md) (#66): "Claude transcript" is its Claude Code transcript JSONL section, "Copilot session state" its Copilot section, "status line" its status-line section. The Claude transcript format is internal to the CLI and the inventory pins it to v2.0.77; re-verify a field name when the CLI updates.

### Sessions per week

A count of sessions that says nothing about when or how long someone works. It has no judgement, target or comparison (owner decision of 2026-12-22, ADR-0029).

- **Formula:** per source and week, the number of distinct `sessionId` values over all stored rows of that week, session-total rows included.
- **Source:** the stored rows that both readers write; no field of its own.
- **Granularity:** week.
- **Unit:** sessions.
- **Stored fields:** `day`, `source`, `sessionId`.
- **Comparable across Claude and Copilot:** no. The two counts are shown side by side and never added.
- **Caveats:** a session with rows in two weeks counts in both, so the weeks do not add up to the number of sessions in the range. Only sessions that the store holds are counted (see "History starts when the store starts").
- **Anti-gaming:** more sessions is not better and fewer is not worse. How work is split over sessions follows the task.

### Tokens per session

- **Formula:** for one session, in one period, `inputTokens + outputTokens + cacheReadTokens + cacheWriteTokens` summed over its rows in that period. Reasoning tokens are part of output and are not added again. Over many sessions the figure is the median of those per-session totals (the median, because a few very large sessions would otherwise decide the average); the sum is shown next to it.
- **Source:** Claude transcript: `message.usage.input_tokens`, `output_tokens`, `cache_read_input_tokens`, `cache_creation_input_tokens`, one entry per distinct `message.id`. Copilot session state: `session.usage_record.usage.*`, where Session Insights derives input as the reported input minus cache read and cache write (see Input tokens).
- **Granularity:** session, within a week.
- **Unit:** tokens.
- **Stored fields:** `sessionId`, `day`, `source`, `inputTokens`, `outputTokens`, `cacheReadTokens`, `cacheWriteTokens` (`reasoningTokens` for the subset).
- **Comparable across Claude and Copilot:** no. The two CLIs count input differently (Claude reports uncached input, Copilot's input is derived and assumed to follow the SDK rule by analogy), use different models and different context handling, so a Claude session and a Copilot session of the same work have different token totals.
- **Caveats:** this equals the existing "Tokens recorded" figure per session, restricted to a period. A session's total covers its resumed parts. Sessions before the store started are missing, so early weeks hold only the sessions whose transcripts still existed at first run.
- **Anti-gaming:** a lower number is not better. Tokens follow the size and difficulty of the task, so no target applies. Chasing fewer tokens per session would push toward less context and less checking, which is the opposite of better use.

### Tokens by type over time

- **Formula:** per source and period, the sum of each type: `inputTokens` (uncached), `outputTokens`, `cacheReadTokens`, `cacheWriteTokens`, and `reasoningTokens` shown as a part of output, never added to the total.
- **Source:** as Tokens per session.
- **Granularity:** week (by `day`).
- **Unit:** tokens.
- **Stored fields:** `day`, `source`, `inputTokens`, `outputTokens`, `cacheReadTokens`, `cacheWriteTokens`, `reasoningTokens`.
- **Comparable across Claude and Copilot:** no, for the reasons of Tokens per session. In addition, cache write is recorded differently (Claude splits it into 5-minute and 1-hour entries; the Copilot side is unverified).
- **Caveats:** the four types add up to the total; reasoning does not. Reasoning tokens are `not available` for a source or version that does not report them, never 0.
- **Anti-gaming:** the mix of types follows how the CLI caches and how the work is shaped; no mix is a goal.

### Model usage over time

- **Formula:** per source and period, share of tokens = the tokens of one `model` divided by the tokens of all models of that source; share of sessions = distinct sessions with at least one row for that `model` divided by distinct sessions with any row. Shares of sessions can add up to more than 100%, because one session can use several models.
- **Model not recorded:** the tokens of stored rows that hold tokens but no model name (Copilot only). A row without tokens does not count here, and neither does a session-total row. These tokens are part of the tokens of all models, so the token shares add up to 100%, and the sessions of this entry are the sessions with such a row.
- **Other models:** in the tokens chart and the table of figures of the trend page only, one line with the sum of the tokens of every model outside the four with the most tokens in the range, "Model not recorded" included when it is not one of the four. It has no session count, because one session can use several of those models. The table of figures lists every model, and then this sum.
- **Source:** Claude transcript: `message.model` (the `<synthetic>` placeholder is excluded). Copilot session state: `session.usage_record.usage.model`, and per-model totals in `session.shutdown`.
- **Granularity:** week.
- **Unit:** % of tokens, % of sessions.
- **Stored fields:** `day`, `source`, `sessionId`, `model`, the four token fields.
- **Comparable across Claude and Copilot:** no. Model identifiers belong to each CLI's own catalogue and a Copilot model can be a Claude model served by another vendor's service, so a model name does not mean the same thing across sources.
- **Caveats:** a model that the CLI renames or versions shows as a new model. The share of sessions says a model was used in the session, not for how much of it.
- **Anti-gaming:** a share is a description, not a goal. Do not steer toward a model because its share is low or high; choose a model for the task.

### Cache-read share

- **Formula:** `cacheReadTokens / (inputTokens + cacheReadTokens + cacheWriteTokens)`, per source and period. It is the share of input-side tokens that was served from the cache. Output tokens are not part of it.
- **Source:** as Tokens per session.
- **Granularity:** week; per session when a session view needs it.
- **Unit:** %.
- **Stored fields:** `day`, `source`, `inputTokens`, `cacheReadTokens`, `cacheWriteTokens`.
- **Comparable across Claude and Copilot:** no. Caching differs between the two services, and the Copilot input count is derived (input minus cache read and cache write), so the same share does not mean the same thing.
- **Caveats:** the share depends on the shape of the work and the cache lifetime. Short sessions and sessions after a pause start cold. A denominator of 0 is "not available".
- **Anti-gaming:** a high share is not a target. It can be raised by repeating a long context and lowered by good work that changes context often.

### Tool failure rate

- **Formula:** `toolFailures / toolCalls`, per source and period, with both counts shown. A call counts as failed when the CLI marks it unsuccessful; this includes calls that were refused by a permission and commands that returned an error, so part of the baseline is normal (the Tool failures figure on Home says the same).
- **Source:** Claude transcript: `tool_use` blocks and the matching `tool_result` with `is_error`. Copilot session state: `tool.execution_start` and `tool.execution_complete` (`success`).
- **Granularity:** week.
- **Unit:** % (and the two counts).
- **Stored fields:** `day`, `source`, `toolCalls`, `toolFailures`.
- **Comparable across Claude and Copilot:** no. The two CLIs have different tool sets, and mark failure differently (`is_error` against `success`), so a rate means something different in each.
- **Caveats:** a percentage is shown only with at least 100 calls in the period, below that the counts only (see the small-sample rule above); the all-history figure on Home uses the same counts. A rate says how often calls failed, not why.
- **Anti-gaming:** a lower rate is not better in itself. Avoiding tools that can fail, or approving everything, lowers the rate and makes the work worse.

### Hook failure rate

- **Formula:** `hookFailures / hooks`, per source and period, with both counts shown.
- **Source:** Claude transcript: `attachment` rows for hook outcomes (`hook_success`, `hook_blocking_error`, and so on). Copilot session state: `hook.start` and `hook.end`.
- **What counts as a run and as a failure:** `hooks` is the number of runs that the CLI recorded. For Claude Code, `hook_success` with a non-zero exit code, `hook_non_blocking_error`, `hook_error_during_execution` and `hook_cancelled` are failures. `hook_blocking_error` and `hook_stopped_continuation` (a hook that blocked an action or stopped the turn) are runs and not failures: they stay in the denominator. A `stop_hook_summary` row is counted in neither. For Copilot CLI a run is a failure when Copilot records it as unsuccessful.
- **No figure for blocks** is stored or shown from the history, for either CLI (owner decision of 2026-12-24, ADR-0008 amendment of #728): it is not established which rows Claude Code writes for each way a hook can block, so such a figure could read zero while hooks do block.
- **Granularity:** week.
- **Unit:** % (and the two counts).
- **Stored fields:** `day`, `source`, `hooks`, `hookFailures`.
- **Comparable across Claude and Copilot:** no. The hook systems and their events differ, and the hooks that run are the ones the user installed.
- **Caveats:** a period with no hook runs is "not available", not 0%. A percentage is shown only with at least 100 runs in the period, below that the counts only. It is not established that Claude Code records every hook run (a successful run that prints nothing may leave no row), so this is a share of recorded runs and can be too high.
- **Anti-gaming:** removing hooks makes the rate disappear. A low rate is not a reason to remove or weaken a hook.

### Permission-denial rate

- **Formula:** `permissionDenials / toolCalls`, per source and period, with both counts shown.
- **Source:** Claude transcript: a user row with a non-accept `permissionDecision` or a `toolDenialKind` (inferred; there is no dedicated field). Copilot session state: a `tool.execution_complete` whose error code is `denied` or `rejected`. Who decided is not needed and is not stored.
- **Granularity:** week.
- **Unit:** % (and the two counts).
- **Stored fields:** `day`, `source`, `toolCalls`. `permissionDenials` is not stored since #728; a page over time needs new storage and a new question first.
- **Comparable across Claude and Copilot:** no. Claude's count is inferred from transcript rows and Copilot's from an error code; the two CLIs ask for permission by different rules, and a Copilot denial can be an automatic one that the user never saw.
- **Caveats:** a percentage is shown only with at least 100 tool calls in the period, below that the counts only (the small-sample rule above covers this rate too). The denial count is a guard count. A denied call that the CLI marks unsuccessful is also counted in Tool failures, so the two rates overlap and are not added. An interruption right after a refusal counts as both an interruption and a denial.
- **Anti-gaming:** a refusal is often the right answer. Loosening the permission rules lowers the rate and also removes a safeguard; the metric must never be used to argue for that.

### Turns per session

- **Formula:** per session in a period: user turns, assistant turns (the main agent) and subagent assistant turns, each summed over the session's rows; over many sessions the median of each. The definitions of the three counts are the ones under "Session counts" (user turns, assistant turns, subagent assistant turns), including the exclusion of report turns.
- **Source:** Claude transcript (user and assistant rows, subagent transcripts) and Copilot session state (`user.message`, `assistant.turn_start`, `agentId`), as described under "Session counts".
- **Granularity:** session, within a week.
- **Unit:** turns.
- **Stored fields:** `sessionId`, `day`, `source`. `userTurns`, `assistantTurns` and `subagentAssistantTurns` are not stored since #728; a page over time needs new storage and a new question first.
- **Comparable across Claude and Copilot:** no. A Claude turn is one API message and a Copilot turn is a `turn_start` event, and Copilot counts some typed commands as user turns that Claude does not.
- **Caveats:** a session's turns say how long a session ran, not how well it went.
- **Anti-gaming:** fewer turns is not better and more turns is not worse. A hard task needs many turns, and a short session can be a wasted one. No target applies.

### Subagent, agent and skill usage over time

- **Formula:** per source and period: the number of subagent invocations and skill invocations (the sum of `subagentInvocations` and of `skillInvocations`), and the share of sessions with at least one of each (distinct sessions with a non-zero count divided by distinct sessions with any row).
- **Per-name usage (consent-gated).** The counts above are stored for every consenting user. Usage per skill, subagent or plugin name (see [Usage by name](#usage-by-name)) exists from the names consent on, for the transcripts that still exist (back-fill) and every later session; names in already-pruned transcripts are lost (see the scope rules and the Schema check). Without the consent the metric is counts only. A name is never taken from a prompt.
- **Source:** Claude transcript: `tool_use` blocks for the Agent, Task and Skill tools. Copilot session state: `skill.invoked` and `skill.invoked_ref` for skills, and the `subagent.started` event (its `agentName`) for subagent invocations. The `agentId` on turn events is the source of `subagentAssistantTurns`, not of invocations. The #66 inventory does not list `subagent.started` yet.
- **Granularity:** week.
- **Unit:** invocations, and % of sessions.
- **Stored fields:** `day`, `source`, `sessionId`, `skillInvocations`, `subagentInvocations`. Agent invocations are not stored: the record has no `agentInvocations` field.
- **Comparable across Claude and Copilot:** no. The two CLIs record different events for these (tool uses against dedicated skill and agent events), and what a subagent is differs between them.
- **Caveats:** the application counts subagents and skills only; no reader records an "agent" invocation, so there is no figure for it (see Schema check). A count moves when a CLI renames the tool or event it is read from, and then reads 0 without a signal (the same limit as for interruptions).
- **Anti-gaming:** more usage is not better. Calling skills or subagents to raise the count wastes tokens, and avoiding them to lower it wastes the tools the user installed.

### Usage by name

- **Formula:** per source, over the selected range (one total per name, not a series), for each kind (skill, subagent, plugin). A name's invocations are the sum of the counts of its name rows whose contribution row is in the range; a name row without a contribution row in the range is left out. A name's sessions are the distinct `sessionId` values of those contribution rows, shown as "n of m sessions", where m is the distinct sessions of that source with any row in the range. Names are listed most used first, then A to Z.
- **Name not recorded:** an invocation of a skill or subagent for which the CLI records no name is stored as `unknown` and listed as "Name not recorded".
- **Coverage:** the name rows of a kind can add up to fewer invocations than the counter of that kind, for example when names were not kept for part of the history. The page then says, for skills and for subagents, "Names kept for x of y skill invocations" (or subagent invocations): x is the sum of the name rows of that kind, "Name not recorded" included, and y the sum of `skillInvocations` or `subagentInvocations` over all contribution rows in the range. There is no counter for plugins, so they have no coverage line.
- **Source:** skills: the Claude `Skill` tool use, and the Copilot `skill.invoked` and `skill.invoked_ref` events. Subagents: the Claude `Agent` and `Task` tool uses, and the Copilot `subagent.started` event; a Claude subagent transcript that no call matches counts as "Name not recorded". Plugins: the plugin name on a Copilot skill invocation only. No Claude reader writes a plugin name, so for Claude plugins are "not available", not 0.
- **Granularity:** the selected range.
- **Unit:** invocations, and sessions.
- **Stored fields:** name rows (`contributionId`, `kind`, `name`, `count`), stored only with the names consent; from the contribution row `day`, `source`, `sessionId`, `skillInvocations`, `subagentInvocations`.
- **Comparable across Claude and Copilot:** no. Names belong to each CLI's own setup, and the two record different events.
- **Caveats:** a renamed skill, subagent or plugin shows as a new name. A plugin's invocations are skill invocations that are also counted under skills, so the kinds are never added up. Agents have no list: no reader records an agent invocation.
- **Anti-gaming:** the list describes the setup. A name high or low in it is not better or worse, and no target applies.

### Harness-in-effect share

- **Formula:** distinct sessions with at least one row whose `harnessUsed` is yes, divided by distinct sessions with any row in the period, per source.
- **Source:** Claude transcript: activation, read from the harness hook path and the version line (ADR-0006), counted as ADR-0026 decides (one activation per session start, only from output that carries harness evidence). Copilot session state: an `activation` from a `sessionStart` `hook.end` whose `additionalContext` carries the version line, which the attribution uses as a version window (ADR-0026, Copilot section), and an `invocation` from a `skill.invoked` or `skill.invoked_ref` event whose plugin name is the harness. ADR-0008's wording that invocation is the only kind Copilot produces is stale.
- **Granularity:** week.
- **Unit:** % of sessions (and the two counts).
- **On the trend page (#70):** the share names no harness version. The store holds none since #728, so a view per version (#72) needs new storage and a new question first.
- **Stored fields:** `day`, `source`, `sessionId`, `harnessUsed`.
- **Comparable across Claude and Copilot:** no. Both CLIs can record an activation (a session-start hook that carries the version line) and an invocation, but the two readers find the evidence and decide the version window by different rules (see the Harness section above), so the same share does not mean the same coverage.
- **Caveats:** this is evidence that the harness was in effect, not that it helped, and not how well it worked. It is a coverage figure, like Session evidence. An incomplete read can turn `harnessUsed` from no to yes, never back; a complete read replaces it (ADR-0008, amendment of #728), so a share can change when a later, complete read corrects a row.
- **Anti-gaming:** it is not an adoption target and says nothing about the user. A session counts when evidence exists, so a share cannot be raised by working better.

### Cost

- **Formula:** none that adds units. No cost figure is stored since #728; a page over time needs new storage and a new question first. It would then keep `costUsd`, `costPremiumRequests` and `costNanoAiu`, each summed on its own per source and period, each labelled by `costLabel`:
  - `reported`: the CLI reported it. Copilot premium requests and nano-AIU are reported by the CLI (`session.usage_record.usage.cost`, and `session.shutdown` totals).
  - `estimated`: computed by the CLI or by Session Insights from list prices. On a subscription or business plan this is a list-price equivalent, not what the user paid. The Claude status line's `cost.total_cost_usd` is of this kind (the CLI says it may differ from the bill).
  - `tokens-only`: no cost source exists, and the tokens are the only measure. The Claude transcript has no cost field, so Claude is `tokens-only` until #76 decides the cost model and a status-line snapshot (keyed by `session_id`, with a decrease read as a reset after `/clear`) is stored.
- A unit is never converted into another (no premium request to dollars) and never summed with another. A figure with no source is "not available", never 0.
- **Source:** Copilot session state: `session.usage_record.usage.cost` (premium requests), `session.shutdown.totalPremiumRequests` and `totalNanoAiu` (cumulative, completed at shutdown, so an abandoned session can lack them). Claude: the status line `cost.total_cost_usd`, not captured today.
- **Granularity:** week; the status-line value is cumulative per session, so it is reconciled as a revision of the same unit, not added as a delta (ADR-0008).
- **Unit:** USD (estimate), premium requests, nano-AIU.
- **Stored fields:** none since #728.
- **Comparable across Claude and Copilot:** no. The units differ (an estimated dollar amount against premium requests and AIU) and they are billed differently, so no sum and no ranking.
- **Caveats:** tokens, not money, are the efficiency measure. A cost figure is an estimate or a count of requests and does not show what was paid. A Copilot session before shutdown has an incomplete total.
- **Anti-gaming:** cost follows the plan, the models and the task. A lower cost is not better, and a figure must not be used to choose cheaper models at the price of the work.

### Schema check

This lists what the metrics above need from the ADR-0008 record schema, and whether the store has it. The check follows the ADR-0008 schema as its amendments and ADR-0021 change it. Two facts about the ADRs matter here:

- ADR-0008 is `Accepted` (2026-12-19), set by its amendment of #544.
- ADR-0021 changed the "never stored" list: repository names and file or folder names only after consent, free text only encrypted and after consent. ADR-0021 also sets a 12-month retention for per-prompt rows (a retention change, item 4 of its decision, not part of the never-stored list); the metric contribution rows stay until cleared. The ADR-0021 amendment of #879 replaces these periods with one the user sets: 3, 6, 12 (the default) or 24 months, or never cleaning up; history stored under the released "no time limit" text is removed by age only after the user accepts the new text, or after a user who declined it chooses a period himself; a longer period brings nothing removed back. The setting is not built yet (#894): until then the fixed 12 months and, for the metric contribution rows, "until cleared" apply, also where this page says "the period the user sets". The ADR-0021 amendment of #619 keeps per-prompt rows in `prompts/`, not in the month files, and also keeps build and test outcomes and effort ratings; all three follow that setting. No metric on this page needs a per-prompt row, a repository name, a file name or free text. Per-name usage needs names, which the names consent below covers.

Fields that the ADR-0008 amendment of #544 added for these metrics, and whether they are stored after the amendment of #728:

| Field | Type | Needed by | Source | Status |
|---|---|---|---|---|
| `permissionDenials` | count | Permission-denial rate | Claude: inferred from transcript rows. Copilot: error code `denied` or `rejected` | not stored since #728; a page over time needs new storage and a new question first |
| `userTurns` | count | Turns per session | Claude and Copilot (see Session counts) | not stored since #728; as above |
| `assistantTurns` | count | Turns per session | Claude and Copilot (main agent) | not stored since #728; as above |
| `subagentAssistantTurns` | count | Turns per session | Claude: subagent transcripts. Copilot: `agentId` on `assistant.turn_start`. | not stored since #728; as above |
| `saltId` | opaque id | every view filtered or grouped by project (#70), and the per-project caveat of every metric here | identifies which salt produced `projectHash` | stored |
| `agentInvocations` against `subagentInvocations` | count | Subagent, agent and skill usage | the application has subagents and skills only | not stored: the record has no `agentInvocations` field |

The other fields of a row are listed under "What the store keeps". A value that a source cannot give is stored as not available, never as 0.

Availability by source (not available is never stored as 0):

| Field | Claude | Copilot |
|---|---|---|
| tokens by type | available (`reasoningTokens` where the transcript has the detail) | available (input derived from the reported input minus cache counts) |
| `harnessUsed` | available, from the activation and its version window | available when the event itself shows the harness (a `sessionStart` hook output with the version line, or a harness skill invocation) |
| tool counts | available | available |
| hook runs and failures | available, for recorded runs; a block is a run and not a failure | available |
| retention of the source | transcripts deleted after `cleanupPeriodDays` (default 30 days) | could not be determined |

Consent-gated data (owner decision of 2026-12-19, see the scope rules):

- **Names.** Stored as name rows (`contributionId`, `kind`, `name`, `count`, where the kind is `skill`, `agent`, `subagent` or `plugin`) in `snapshots/names/`, only for a user who gave the `agent-names` consent. Without it only the counts above are stored. The ADR-0008 amendments of #544 and #562 carve these names out of the never-stored list. There is no allowlist or filter. Withdrawing the consent deletes the names. Per-name usage covers the transcripts that still exist at the consent (back-fill) and every later session; names in transcripts already pruned are lost.
- **Project hash salt.** The salt behind `projectHash` is not recoverable. It is kept in `snapshots/salt.json`: a Clear keeps it, and withdrawing `usage-history` deletes it. Each row carries a `saltId`, so that a lost or new salt shows as a labelled break in a project's history and not as silent mis-counting.

Open points for implementation, not blocking this page: the five token fields are summed once per contribution, so #69 must make sure every field above is revised, not added again, when a session is re-read (ADR-0008, overlap-aware reconciliation).

### Tokens by type, info dialog

**Title:** Tokens by type

**Lead:** How many tokens of each type the stored sessions of each week used.

**Use it to**
- See which types of token make up the use of each week.
- Check how much of the input was written to or read from the cache.

**What the terms mean**
- **Input tokens:** tokens sent to the model that were neither read from nor written to the cache.
- **Output tokens:** tokens the model wrote, reasoning included.
- **Cache read and cache write:** tokens served from the prompt cache, and tokens stored in it.
- **Reasoning:** a part of the output tokens, not an extra type.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- Totals reported at the end of a session are not added to the weekly figures.
- A source that does not report a type shows "not available" for it, never 0.

**Reading the figures**
- The four types add up to the total; reasoning does not.
- Claude and Copilot count input differently, so their figures are not comparable.

**How it is calculated**
- Each type is the sum of that field over the stored rows of the week, per source.
- Formula: `total = input + output + cache read + cache write`

**Card line:** The mix of types follows how the CLI caches and how the work is shaped; no mix is a goal.

### Models, info dialog

**Title:** Models

**Lead:** Which models the stored sessions of each week used, in tokens and in sessions.

**Use it to**
- See which models the sessions of each source used.
- Notice when a model starts or stops appearing.

**What the terms mean**
- **Model not recorded:** tokens of stored rows that hold tokens but no model name (Copilot only).
- **Other models:** the sum of every model outside the four with the most tokens in the range, in the tokens chart and the table.
- **Share of sessions:** sessions that used a model at least once, out of all sessions of that week.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- A model that the CLI renames or versions shows as a new model.

**Reading the figures**
- Shares of sessions can add up to more than 100%, because one session can use several models.
- A share of sessions says a model was used, not for how much of the session.

**How it is calculated**
- Tokens of a model are the sum of the four token types of its rows. Sessions of a model are the sessions with at least one row for it.
- Formula: `token share = tokens of one model ÷ tokens of all models`

**Card line:** A share is a description, not a goal. Choose a model for the task.

### Sessions, info dialog

**Title:** Sessions

**Lead:** How many sessions have stored rows in each week.

**Use it to**
- See how much of each week the other figures rest on.

**What the terms mean**
- **Session:** one session of Claude Code or Copilot CLI that the usage history holds.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- Only sessions that the usage history holds are counted.
- A count says nothing about when or how long someone works.

**Reading the figures**
- A session with rows in two weeks counts in both, so the weeks do not add up to the number of sessions in the range.

**How it is calculated**
- The number of different sessions over all stored rows of the week, per source.
- Formula: `sessions = different session ids in the week`

**Card line:** More sessions is not better and fewer is not worse. How work is split over sessions follows the task.

### Tool calls and failures, info dialog

**Title:** Tool calls and failures

**Lead:** How many tool calls each week had, and how many of them failed.

**Use it to**
- Check whether the share of failed tool calls changes after a change to the setup.
- See how many calls a failure rate rests on.

**What the terms mean**
- **Failed:** the CLI marks the call unsuccessful. This includes calls that a permission refused.
- **Too little data:** fewer than 100 tool calls in the week, so only the counts are shown.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- A week without any tool call has no rate: it is "not available", not 0%.

**Reading the figures**
- A rate says how often calls failed, not why.
- Claude and Copilot mark failure differently, so their rates are not comparable.

**How it is calculated**
- Failed tool calls and all tool calls are summed over the stored rows of the week, per source.
- Formula: `failure rate = failed tool calls ÷ tool calls`

**Card line:** A lower rate is not better in itself. The rate also falls when tools that can fail are used less.

### Hook runs and failures, info dialog

**Title:** Hook runs and failures

**Lead:** How many hook runs were recorded each week, and how many failed.

**Use it to**
- Check whether hooks fail more or less after a change to the setup.
- Notice a week in which hooks started to fail.

**What the terms mean**
- **Hook run:** one run of a command that the CLI starts by itself at a set moment, because the setup or a plugin asks for it.
- **Failed:** the CLI recorded the run as unsuccessful. For Claude this includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn.
- **Too little data:** fewer than 100 hook runs in the week, so only the counts are shown.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- 0 means that none was recorded. For hook runs, that is also the case when no hooks are set up.
- A week without a recorded hook run has no rate: it is "not available", not 0%.
- This card does not show how often a hook blocked an action or stopped the turn. A tool call that a hook blocked can count as a failed tool call.
- A Copilot block counts as an ordinary run, or as failed when Copilot records it as unsuccessful.
- Claude Code may not record every hook run. The rate is a share of the recorded runs, so it can be higher than the real one.
- For Claude, the summary that follows Stop hooks is not counted as a run.

**Reading the figures**
- A rate says how often hooks failed, not why.
- Claude and Copilot record failure differently, so their rates are not comparable.

**How it is calculated**
- Recorded hook runs and failures are summed over the stored rows of the week, per source.
- Formula: `failure rate = failed hook runs ÷ hook runs`

**Card line:** A lower rate is not better in itself, and is no reason to remove a hook. This card does not show how often a hook blocked an action or stopped the turn.

### Skills and subagents, info dialog

**Title:** Skills and subagents

**Lead:** How often skills and subagents were called in each week, and in how many sessions.

**Use it to**
- See whether the skills and subagents of the setup are in use.
- Notice a change after adding or removing one.

**What the terms mean**
- **Invocation:** one call of a skill or a subagent.
- **Sessions with at least one:** sessions of the week that called one or more, out of all sessions of that week.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- Agent invocations are not stored, so there is no figure for them.
- No name is shown here: these are counts.

**Reading the figures**
- A count moves when a CLI renames the tool or event it is read from, and then reads 0 without a signal.

**How it is calculated**
- Invocations are summed over the stored rows of the week; sessions are those with a count above 0.
- Formula: `share of sessions = sessions with a call ÷ sessions of the week`

**Card line:** More usage is not better in itself. Every skill or subagent call uses tokens.

### Usage by name, info dialog

**Title:** Usage by name

**Lead:** Which skills, subagents and plugins the stored sessions used, by name, in the selected range.

**Use it to**
- See which skills, subagents and plugins of the setup are in use.
- Notice that a name no longer appears after a change to the setup.

**What the terms mean**
- **Invocation:** one call of a skill or a subagent, a skill from a plugin included.
- **Sessions:** the sessions that called the name at least once, out of all sessions of that source in the range.
- **Name not recorded:** calls for which the CLI records no name.
- **Names kept for:** how many calls are in the list, Name not recorded included, when names were not kept for part of the history.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- Names are kept and shown only with your permission to keep them.
- A plugin's invocations are also counted under skills, so the kinds are never added up.
- Claude records no plugin name, so plugins are not available for Claude.
- There is no list of agents: no reader records an agent invocation.

**Reading the figures**
- A renamed skill, subagent or plugin shows as a new name.
- Claude and Copilot record different events, so their lists are not comparable.

**How it is calculated**
- The invocations of a name are summed over the stored rows in the range, per source and kind.
- Names are listed most used first, then from A to Z.
- Formula: `sessions of a name = different sessions with a row for that name`

**Card line:** The list describes the setup. A name high or low in it is not better or worse, and no target applies.

### Harness in effect, info dialog

**Title:** Harness in effect

**Lead:** In how many sessions of each week the MSDC harness was in effect.

**Use it to**
- Check in how many sessions of each week there is evidence of the harness.
- Notice weeks in which fewer sessions show evidence of it, for example after an install on another profile.

**What the terms mean**
- **In effect:** the session holds evidence that the harness was loaded or one of its skills was used.
- **Share:** those sessions out of all sessions of the week.

**About the data**
- Claude and Copilot are shown side by side and never added up.
- A week without stored sessions is a gap in the chart, never 0.
- No harness version is named here.
- A session whose version is unknown still counts as in effect.

**Reading the figures**
- This is evidence that the harness was in effect, not that it helped or how well it worked.

**How it is calculated**
- Sessions with a stored row that holds evidence of the harness are counted, per week and source.
- Formula: `share = sessions with the harness in effect ÷ sessions of the week`

**Card line:** It is not an adoption target and says nothing about the user.

## Developer insights

These metrics describe how the running user works with an AI CLI: per prompt, per session and per repository. They feed the Working style page (#373) and the session pages (#369), and the backend work of #252, #254, #255, #256, #257 and #259. No screen shows them yet, and a screen shows nothing that is not defined here. They use the field set of "Usage metrics over time" and do not repeat its rules. They never measure the developer's performance or output, and none of them is a target (see "Anti-gaming" in each metric). They describe sessions, repositories and the setup, never the developer (owner decision of 2026-12-20, #503).

### Scope and rules for developer insights

- **The rules of "Usage metrics over time" apply here and are not repeated:** consent first; per user on the user's machine; no team data and no delivered work; contributions, not totals; ISO weeks by the local `day`; the `saltId` break for per-repository views; Claude and Copilot kept apart; not available is not zero; small samples; history starts when the store starts. Read them in [Scope and rules for these metrics](#scope-and-rules-for-these-metrics).
- **Own sessions only.** Every figure is computed from the running user's own sessions, on the user's machine (ADR-0017). No metric uses another person's sessions, team data or Azure DevOps data, and none compares people.
- **Every figure is per source.** Signals, baselines, medians and labels are computed per `source`, Claude and Copilot, and are never pooled or compared across the two. A repository used with both CLIs can have two labels, one per CLI.
- **Not stored until a lawful basis exists.** This page defines metrics; it decides no lawful basis and creates none. Each metric names the kind of record it needs, and none is stored until the ADR-0021 amendment gives that kind a basis. The ADR-0021 amendment of #543 has five consents: `usage-history`, `agent-names`, `prompt-records`, `effort-ratings` and `build-test-outcomes`. `usage-history` covers only the contributions of "Usage metrics over time" (its decision 1), and no consent covers per-session or derived records (decision 2). `prompt-records`, `effort-ratings` and `build-test-outcomes` have a basis, and the ADR-0021 amendment of #619 gives their storage design; they are kept for the period the user sets, by default 12 months (ADR-0021 amendment of #879). Nothing of them is stored until the store of #252 exists and the user gives that kind's consent. `build-test-outcomes` also waits for the confirmation of the ADR-0021 item 7 interpretation (D3, metric 8). The ADR-0021 amendment of #872 adds `ai-prompt-analysis` for the AI judging, and the amendment of #621 adds three consents: `correction-labels` to store corrections, `start-of-session-counts` to store the two counts before the first edit, and `parallel-sessions` to store the number of parallel sessions. Each metric's Store and gate line ends with "lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later)". The amendment may still defer a kind.
- **Being defined on this page does not bring a field under "keep usage history"; each field is covered only by the consent that the ADR-0021 amendment names for its kind.**
- **Never stored.** Prompt text, tool arguments, tool output, file contents and paths, and branch names are never stored by any metric here. Where a command or a branch name is needed (metrics 8 and 9), it is used in memory to choose a category or a count and then discarded.
- **Dimensions.** Each metric lists the dimensions it can be cut by, from this set: prompt, session, repository (`projectHash`), week (ISO), task type (from #259, "not available" without that consent) and harness version (later, from the attribution of #72). A dimension that a metric does not offer has its reason on its Dimensions line.
- **Minimum per metric.** Each metric has a Minimum line. A figure below its minimum shows "too little data" with what is missing, no colour and no comparison. The period unit is the ISO week, and the minimum is per source and per week unless the line says otherwise. A week that meets the minimum is a "week with data".
- **Comparisons.** Only the comparisons of "Rules for every metric" exist. For the period comparison (Working style, #373), the value of the last complete ISO week is compared with the median of at least 4 earlier weeks with data in the selected range, and that week must meet the minimum too. Below that: "too little data", no colour, no comparison. Above it: the signed difference and its basis, also with no colour (see "Rules for every metric"). The stored weekly figure of Parallel tasks (c) is shown for the last complete ISO week only and is not compared. On Working style, a range of N weeks is the last N complete ISO weeks, ending with the compared week; "All" is every complete week since the store started. The ISO week in progress is shown in addition and is not counted in the range. On Working style, the ISO week in progress is shown apart from the complete weeks as "This week so far", with its dates from the Monday of the week to today, its value and its sample, as a line of text under the chart and not as a point of it (the line is not shown while its sample is 0). The chart ends at the last complete week. Where the figure is compared, it also has one flat line at your own median of the earlier weeks with data. The week in progress is not compared, it is not one of the weeks of the median, and it shows no difference, colour or projection to a full week (owner decision of 2026-12-20, #373). On Working style, the build and test failure rate and the effort rating share are shown for the last complete ISO week only: not for the week in progress and not for earlier weeks, and they are not compared. The repository friction label is the other comparison (see [Repository friction label rule](#repository-friction-label-rule)).
- **Medians and the Working style page.** A median of an even number of values is the mean of the two middle values. Working style shows the weekly median of Context size per prompt, not its p90. On Working style, Agent working time per prompt is not shown, because it can include the time at permission prompts, which is shown only inside one session (owner decision of 2026-12-20, #373).
- **Fields.** Each metric lists Formula, Source, Granularity, Dimensions, Unit, Minimum, Stored fields, Store and gate, Privacy source, Comparable across Claude and Copilot, Own sessions only, Caveats and Anti-gaming, in that order. A Terms line follows Formula where a word needs defining. The **Privacy source** line names the data source of the privacy sentence that an info dialog for the metric ends with (see "Rules for every metric"): `transcripts`, `your ratings` or `classification by your own CLI`. The last two are new sources: the dialog that first shows a figure from one needs a true sentence for it, with the owner's agreement, as the design system says. The info dialog sections for these metrics are written by the pages that show them (#373, #369), each with its content module and agreement test.
- **Sources.** "Claude transcript" and "Copilot session state" refer to the sections of [the data inventory](investigations/ai-usage-data-inventory.md) (#66), as above. The prompt-level signals are in [the prompt-level signals investigation](investigations/prompt-level-signals.md) (#249), cited by question. Tool names below are those seen in the owner's own history on 2026-12-19 (structure only, counts only). A tool name never seen is not in a list, except the Claude tools `MultiEdit` and `NotebookEdit` (edit tools) and `WebFetch` (a search tool), which are listed before they are seen because metrics 6 and 7 store no list version, so a later addition would silently mix old and new history; the lists of metrics 6 and 7 are fixed, and changing either needs a list-version field first, added in the same change as the list change. For a metric that stores a version (`allowlistVersion`, `labelVersion`, `ruleVersion`), a change to its list or rules is a new version.
- **Store kinds.**
  - **Per-prompt records** (ADR-0021's per-prompt kind, JSON-lines in `prompts/`, kept for the period the user sets), for metrics 1 and 3. Each record carries `source`, `sessionId`, `projectHash` and `saltId` itself, because the consents are independent and nothing may rely on a join with another kind. Metric 2 (agent working time) is not stored (ADR-0021 amendment of #619).
  - **Count records** (their own store, separate from the usage history; ADR-0021 amendment of #621), for metrics 6, 7 and 9(b): per source, session and day for metrics 6 and 7, and one number per source and day for metric 9(b).
  - **Fields on the day contribution rows** (ADR-0008), for `interruptions` (the label's interruptions signal). No consent of the ADR-0021 amendment covers it yet, so it is not stored until a later amendment names one. The per-session figure is derived from it at read time. See the Developer insights schema check for the row that carries each field and how a session adds up.
  - **Build and test outcomes**, its own record kind under its own consent, independent of history (JSON-lines in `outcomes/`, kept for the period the user sets), for metric 8.
  - **Derived records** (labels, `insights.db`, removed with their sources), for metric 5 and the label of metric 11. Stored corrections (metric 5) are the exception: they are kept after their source is gone (ADR-0021 amendment of #621).
  - **User-entered records** (ratings, `insights/insights.db`, kept for the period the user sets after the rating's `day`), for metric 10.
  - Metrics 4 and 9(a) are not stored: they are computed at read time from the transcripts still present (metric 4 for one session at a time). Where a session's time went is not stored either: it is worked out when the transcript is parsed, kept in memory with the session list, never written to disk, and shown for one session at a time. The same holds for Events in the prompt timeline.

| Metric | Unit | Granularity | Store kind | Comparable across Claude and Copilot |
|---|---|---|---|---|
| [Context size per prompt](#context-size-per-prompt) | tokens | prompt | per-prompt | no |
| [Agent working time per prompt](#agent-working-time-per-prompt) | seconds | prompt | not stored | no |
| [Blocked time per prompt](#blocked-time-per-prompt) | permission waits (count per prompt; per 10 prompts from the session up); seconds within one session | prompt | per-prompt (the count only) | no |
| [User reply time per prompt](#user-reply-time-per-prompt) | seconds | prompt, within one session | not stored (read time) | no |
| [Corrections per 10 prompts](#corrections-per-10-prompts) | corrections per 10 prompts | session | derived | no |
| [Clarifying questions at the start](#clarifying-questions-at-the-start) | questions | session | count records | no |
| [Searches before the first edit](#searches-before-the-first-edit) | tool calls | session | count records | no |
| [Build and test failure rate by command category](#build-and-test-failure-rate-by-command-category) | % and counts | session, per period | build and test outcomes | no |
| [Parallel tasks](#parallel-tasks) | repositories, other sessions | week, session | count record (stored part) | no |
| [Where a session's time went](#where-a-sessions-time-went) | milliseconds | session and subagent, within one session | not stored (read time) | no |
| [Events in the prompt timeline](#events-in-the-prompt-timeline) | events | prompt, within one session | not stored (read time) | no |
| [Effort rating share](#effort-rating-share) | % of rated sessions | session | user-entered | no |
| [Repository friction signals and label](#repository-friction-signals-and-label) | label and signals | repository, week | derived | no |

### Context size per prompt

- **Formula:** the tokens of the first request after a user prompt. Claude: `input + cache read + cache write` of the first assistant request in the prompt's `parentUuid` chain. Where no request of the main transcript reaches the prompt through its chain, the fallback is the first request after it whose chain reaches no prompt and no command, before the next prompt or command, both judged by time and then by the order in the transcript. Sidechain rows and report turns never count, and a request that lacks one of the three parts, or whose parts add up to 0, gives no figure. Copilot: `inputTokens` of the first `session.usage_record` of the main agent after the prompt and before the next one (cache read is probably included; whether cache write is, is not determined). A prompt with no such request is "not available". Over many prompts: the median, with p90.
- **Terms:** a user prompt is a user turn as defined under "Session counts". Context size is what the model was given for the first request, not what the user typed. `promptId` is the `uuid` of the prompt's row (Claude) or the `id` of its event (Copilot). `promptIndex` counts the prompts of a session from 0, by time and then by the order in the transcript.
- **Source:** Claude transcript (`message.usage` of the first assistant request) and Copilot session state (`session.usage_record`); the prompt-level signals investigation, Q1 and the Copilot section; #254.
- **Granularity:** prompt.
- **Dimensions:** prompt, session, repository, week, task type, harness version.
- **Unit:** tokens.
- **Minimum:** 20 prompts with a value, per source and week.
- **Stored fields:** `source`, `sessionId`, `projectHash`, `saltId`, `promptId`, `promptIndex`, `day`, `contextTokens`. Metric 3 adds its field to the same record.
- **Store and gate:** per-prompt records (`prompt-records`), in `prompts/`, kept for the period the user sets, by default 12 months (ADR-0021 amendment of #879). Nothing is stored until the store of #252 exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs count input and cache differently, and Copilot's figure is a proxy.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** Copilot's figure is a proxy (cache write undetermined), and some prompts have no usage record (254 of 1,232 in the investigation), which are "not available". Compaction resets the figure.
- **Anti-gaming:** a smaller context is not better. Starving the agent of context to lower the figure makes the work worse.

### Agent working time per prompt

- **Formula:** the sum of the gaps between two activity rows of the main agent in which its turn was running, from the prompt until its part closes: at the next prompt, at a Claude command, its output or a bash-mode row, or at the last row. A turn is running while it has not ended or a call is open (tool, subagent, question or plan approval). Time in which only questions or plan approvals are open does not count: the agent is waiting for the user (owner decision, #871). While a tool or subagent call is open next to them, the time counts. Work of a background subagent whose call has already closed does not make it count. Idle time between two turns does not count, also when a background task starts the agent again later; that later work does count. A gap across a report turn and a gap that ends at a prompt that was not sent while the agent worked never count. Work belongs to the prompt delivered last by time, also when that prompt was sent while the agent worked. Work after a Claude command belongs to no prompt until the next prompt.
- **Terms:** activity rows and the end of a turn are those of [Where a session's time went](#where-a-sessions-time-went). The value is not available, never a part of the time, when the prompt has no time, when no agent row follows it before its part closes, when the turn was still running as its part closed (unless the next prompt was sent while the agent worked: so also for the last prompt of a running session, after a killed CLI, and for a command typed during the turn), or when the prompts of the activity and of the timeline do not match in number.
- **Source:** Claude transcript and Copilot session state; the prompt-level signals investigation, Q4 and the Copilot section; #254; #871.
- **Granularity:** prompt.
- **Dimensions:** prompt, session, repository, week, task type, harness version.
- **Unit:** seconds.
- **Minimum:** 20 prompts with a value, per source and week.
- **Stored fields:** none. `agentWorkingMs` is not stored (ADR-0021 amendment of #619, decision 8).
- **Store and gate:** not stored, until a separate decision brings it back; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later). Worked out from the transcript, kept in memory, never stored, and returned for one session at a time.
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs mark the end of a turn differently.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** it holds permission waits, for both CLIs (for Copilot until #560). Claude's transcript does not show how long they took, and Copilot's is not read until #560, so they are not left out. The figure also includes tool execution and waiting on subagents, and a question or plan approval open next to such a call, so the sum over a session is not the working time of [Where a session's time went](#where-a-sessions-time-went). It leaves out the short gaps around Copilot's `assistant.turn_end` and Claude's stop hooks after the last answer. Long tasks run long. Because it holds the user's own time, it is shown inside one session only and is never cut by repository or week (ADR-0029, item 5), although the Dimensions line names them.
- **Anti-gaming:** it describes the session, not the user's productivity. It is never a target, and never a measure of how hard anyone worked.

### Blocked time per prompt

- **Formula:** **Copilot:** from `permission.requested` to the `permission.completed` with the same `requestId`, summed per prompt. A request with no completion has no blocked time ("not available") and is not a permission wait. **Count:** the permission waits of a prompt; from the session up, the rate is `10 x permission waits / prompts with a count, in sessions that write permission events`. The stored count does not split approvals from denials. **Copilot, which requests count:** only a request that the user had to decide: a `permission.completed` whose `decisionSource` is `human_response` and whose result kind starts with `approved` (also for the session or the location) or `denied`. A request that a policy, a rule, a hook, the assisted-approval judge or the unattended fallback decided does not count, and neither does one cancelled by an abort or one without a decision source (owner decision of 2026-12-29, #870). Each request counts once, for the prompt that is running when its completion is read, subagent requests included; completions in a report turn are ignored. **Claude:** the duration is not available as a figure; at most an upper bound (`tool_result` time minus `tool_use` time on human-approved calls), labelled as an upper bound, computed at read time for one session and never shown next to a Copilot figure. The count of permission waits is taken from the transcript (#869). Each tool-result row counts at most once, and never the results of `AskUserQuestion` (a clarifying question, metric 6) or `ExitPlanMode` (a plan approval or rejection), which can carry the same values but are not permission waits. The list of left-out tools is fixed at these two, because `permissionWaits` has no version field and a later change would mix old and new history (owner decision of 2026-12-20, #503). A wait is a result whose `permissionDecision.source` is `user_temporary`, `user_permanent` ("Yes, and don't ask again") or `user_reject`, or a result without a source whose `toolDenialKind` is `user-rejected` with `toolDenialBeforeRun` and `toolDenialByPerson` both true (a refused or a dismissed question; the transcript writes both alike). The sources `config`, `hook`, `invalid_input` and `user_abort` are no wait, and neither is an error result without a source and without a `toolDenialKind` (a successful result without both gives the prompt no count). A wait belongs to the prompt that is running at the time of the result, subagents included.
- **Terms:** blocked time is the time the agent waited for a permission decision, not the time a tool ran. A permission wait is one request that the user decided (Copilot) or, for Claude, one tool result that is a wait by the Formula above. Only a prompt with a count is in the denominator and in the Minimum; a prompt whose count is not available (`null`) is in neither. A Claude session writes permission events when at least one tool result outside a report turn names a decision source, or is a refused or dismissed question; in any other session every prompt's count is `null`. A Claude prompt also has no count (`null`) when: a result under it has another source, or has another `toolDenialKind` without a source (`user-rejected` without both fields, `interrupted`, an unknown kind); a successful result under it has no source and no `toolDenialKind` (only an error result without both is no wait); the tool call of a wait is in none of the session's files; a wait comes after a slash command, a `!` row or a report prompt and before the next prompt, and its call was not certainly made after the prompt and before that row (calls the main agent made in the report turn are left out); or it was not typed in the terminal CLI (`entrypoint` `cli` and a `promptSource` other than `sdk`) or the desktop app (`entrypoint` `claude-desktop`). A Copilot session writes permission events, in the sense of this metric, when at least one completed request outside a report turn names its decision source; in any other session the count is not available (`null`), not 0. The count is taken per 10 prompts of the sessions that write permission events, because other sessions record no waits at all. How often the agent waits follows the permission setup; how long it waits is mostly the user's own decision time, so the duration is treated like user reply time (owner decision of 2026-12-20, #503).
- **Source:** the prompt-level signals investigation, Q4 (Claude) and Q4 (Copilot); #256. The Copilot reader reads the count since #870 and the Claude reader since #869; the duration still needs #560, which also decides which requests it covers.
- **Granularity:** prompt.
- **Dimensions:** for the count of permission waits: prompt (the whole count of one prompt), session, repository, week, harness version; for the duration: prompt and session only (owner decision of 2026-12-20, #503). No task type: blocked time follows the permission setup, not the task, and splitting it by task type would cut a small Copilot-only sample further.
- **Unit:** permission waits (a count per prompt; per 10 prompts from the session up); seconds (the duration, within one session).
- **Minimum:** for the count, 30 prompts in sessions that write permission events, per source and week; for the duration inside one session, none (it is a sum).
- **Stored fields:** `permissionWaits` (a count) on the per-prompt record of Context size per prompt. The duration is not stored; it is computed at read time from the session's transcript while it exists.
- **Store and gate:** per-prompt records (`prompt-records`), in `prompts/`, kept for the period the user sets, by default 12 months (ADR-0021 amendment of #879). Nothing is stored until the store of #252 exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later). The Copilot count is read since #870 and the Claude count since #869; the duration needs the reader change of #560.
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. Claude's count comes from a recorded decision source, and for a refused or dismissed question from the denial fields (without the `AskUserQuestion` and `ExitPlanMode` results), and its duration is an upper bound only; Copilot's comes from request and completion events. A dismissed question is a wait for Claude, because the transcript writes it like a refusal, and not for Copilot, which writes it as cancelled.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Permission events, a deliberate and narrow exception (owner decision of 2026-12-19).** Of `permission.requested`, only the `requestId` and the timestamp are used; the count does not read this event. Of `permission.completed`, for blocked time, its `requestId` and timestamp are used for every result kind (the count uses `requestId`, the result kind and the decision source), in addition to the three fields it already uses for denials (see "Permission denials", Limit). No other field of either event is used, kept or logged, and that includes `data.permissionRequest`, which for a shell request can hold the command. Each line is parsed whole in memory and discarded, as for every event the reader reads. A permission event still does not count as session activity.
- **Caveats:** for Claude the duration is an upper bound only, labelled, and only the count is stored. For the Claude count: a dismissed question counts, unlike for Copilot; a source `user_abort` or `invalid_input` is no wait; a prompt with a refusal that lacks one of the two fields, or with a command the user stopped, has no count; an error result without a source and without a `toolDenialKind` is read as no wait, which the transcript does not prove; only prompts typed in the terminal CLI or the desktop app can have a count; in one count of the owner's history about 9% of the waits came after a command, and those prompts mostly have no count; a renamed source, denial kind or `entrypoint` gives "not available". Copilot's figures exist only in sessions that write permission events (24 of 106 sessions in the owner's history); elsewhere they are "not available". The permission-waits signal of the repository friction label is Copilot only. A program that uses the Copilot SDK and approves by itself without naming a source is recorded as a user decision, so its count is too high. `decisionSource` is experimental: a renamed value gives a count that is too low, and a removed field gives "not available".
- **Anti-gaming:** loosening permission rules lowers it and removes a safeguard. Never argue for that from this figure. The duration describes the session, never how fast the user decides; it is never trended, compared across sessions or used as a signal (owner decision of 2026-12-20, #503).

### User reply time per prompt

- **Formula:** from the main agent's last end of turn to the next human prompt. The end of a turn is, for Claude, the latest of the main agent's last assistant row, a `system.turn_duration` row and an interrupt marker; for Copilot, the main agent's last `assistant.turn_end` or an abort by the user. It counts only when it lies after the previous prompt and not after this one. A prompt has no reply time ("not available") when it is the first, when it or the previous prompt has no time, when a report turn lies between the two, when no end of a turn counts, or when it was typed while the agent was still working (Claude `promptSource` `queued`; Copilot `delivery` `steering` or `queued`). Resumes inflate the tail, so the median is shown, with p90 marked as such.
- **Terms:** reply time is the time between turns that the user took; it is not the time the user spent working on the answer.
- **Source:** the prompt-level signals investigation, Q4 and the Copilot section (the last main-agent `turn_end` to the next human `user.message`); #254.
- **Granularity:** prompt.
- **Dimensions:** prompt, session. Nothing else: reply time is the user's own time between turns, so a cut across sessions (repository, week, task type or harness version) would describe the user, not a session (owner decision of 2026-12-20, #503).
- **Unit:** seconds.
- **Minimum:** 5 prompts with a value in the session, for the session median and p90; a single prompt has no minimum.
- **Stored fields:** none.
- **Store and gate:** not stored; computed at read time from the session's transcript while it exists, because a stored history of reply times would record the user's pace and breaks (owner decision of 2026-12-20, #503).
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs mark turns differently.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** resumes, breaks and the end of the working day inflate it. The median is shown, and p90 is marked.
- **Anti-gaming:** it describes the session, not the user's responsiveness. It is not time tracking and never a target. It is never trended, compared with a median, used as a repository signal, a recommendation's evidence or a report figure (owner decision of 2026-12-20, #503).

### Corrections per 10 prompts

- **Formula:** `10 x prompts labelled correction / labelled prompts`, per session and per period. "Not available" without the classification consent of #259.
- **Terms:** a correction is a prompt that #259's label set marks as correcting the agent's previous answer. The label set is versioned (`labelVersion`).
- **Source:** #259 labels, from the user's own CLI behind the AI-call gate of #258. There is no keyword fallback.
- **Granularity:** session.
- **Dimensions:** session, repository, week, task type, harness version. No prompt: the figure is a rate over prompts, so it has no value for one prompt.
- **Unit:** corrections per 10 prompts.
- **Minimum:** 30 labelled prompts, per source and week.
- **Stored fields:** `source`, `sessionId`, `projectHash`, `saltId`, `promptId`, `day` (local date of the prompt, not of the classification), `correction`, `labelVersion`, `confidence`.
- **Store and gate:** derived records (`insights.db`), behind the AI-call gate of #258 and the classification consent (`ai-prompt-analysis`). Storing needs its own consent, and stored corrections are kept after their source is gone, until the retention setting, a delete or a withdrawal removes them (ADR-0021 amendment of #621). The retention period counts from `day`. Nothing is stored until the store exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `classification by your own CLI` (a new source; see the scope rules).
- **Comparable across Claude and Copilot:** no. A label is a model judgement over each CLI's own prompts.
- **Own sessions only:** yes. Only the running user's own prompts are classified, with the user's own CLI.
- **Caveats:** a model judgement with a confidence. It changes when the label version changes.
- **Anti-gaming:** lower is not better. Avoiding a needed correction to lower it makes the work worse.

### Clarifying questions at the start

- **Formula:** the main agent's question-tool calls before the first edit tool call of the session. A session with no edit is "no edit": it is left out of the median and is never 0. Plain-text questions are a separate labelled count from #259, only with that consent.
- **Terms:** "at the start" means before the first edit tool call of the session. A question tool is Claude `AskUserQuestion` and Copilot `ask_user`. An edit tool is Claude `Edit`, `Write`, `MultiEdit` and `NotebookEdit`, and Copilot `edit`, `create` and `apply_patch` (`MultiEdit` and `NotebookEdit` were not seen in the owner's history, and are listed so that a later sighting changes no earlier figure).
- **Source:** the prompt-level signals investigation, Q2 (`AskUserQuestion`) and the Copilot section (`ask_user`); #259 for the plain-text part.
- **Granularity:** session.
- **Dimensions:** session, repository, week, task type, harness version. No prompt: the figure is counted over the start of a session.
- **Unit:** questions.
- **Minimum:** 5 sessions with an edit, per source and week.
- **Stored fields:** `source`, `sessionId`, `day`, `projectHash`, `saltId`, `questionsBeforeFirstEdit` and `hadEdit` (see the Developer insights schema check).
- **Store and gate:** count records, under the consent for questions and searches (ADR-0021 amendment of #621). Nothing is stored until the store exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later). The plain-text part is a derived record behind #258 and is not stored.
- **Privacy source:** `transcripts` (the plain-text part: `classification by your own CLI`).
- **Comparable across Claude and Copilot:** no. The two CLIs have different question tools and different edit tools.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** only question-tool calls count. A question asked in plain text needs classification.
- **Anti-gaming:** more or fewer is not better. A good question saves work, and suppressing questions defeats the point.

### Searches before the first edit

- **Formula:** the main agent's search and read tool calls before the first edit tool call. A session with no edit is "no edit": it is left out of the median and is never 0.
- **Terms:** a search tool is, for Claude, `Grep`, `Glob`, `Read`, `WebSearch` and `WebFetch` (`WebFetch` is listed before it is seen in a search count, as `MultiEdit` and `NotebookEdit` are), and for Copilot `grep`, `rg`, `glob`, `view` and `web_fetch`. An edit tool is as under Clarifying questions at the start. `Read` and `view` are counted because reading files is how an agent looks for the place to change.
- **Source:** Claude transcript and Copilot session state (tool use rows; inventory sections for both).
- **Granularity:** session.
- **Dimensions:** session, repository, week, task type, harness version. No prompt: the figure is counted over the start of a session.
- **Unit:** tool calls.
- **Minimum:** 5 sessions with an edit, per source and week.
- **Stored fields:** `source`, `sessionId`, `day`, `projectHash`, `saltId`, `searchesBeforeFirstEdit` and `hadEdit`.
- **Store and gate:** count records, under the consent for questions and searches (ADR-0021 amendment of #621). Nothing is stored until the store exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs have different search tools and different edit tools.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** a session with no edit is left out. The tool lists are per CLI version.
- **Anti-gaming:** more or fewer is not better. Reading before editing is often right.

### Build and test failure rate by command category

- **Formula:** `failures / runs` per category `<ecosystem>:<action>`. There are 11 ecosystems (`dotnet`, `node`, `python`, `jvm`, `go`, `rust`, `ruby`, `php`, `swift`, `elixir`, `native`) and 4 actions (`build`, `test`, `lint`, `install`), so at most 44 categories. A fixed, versioned classifier chooses the category from the shell command. The command text is used only to choose a category; the classifier never stores, logs or sends it. A command that is in no category is `other`, and `other` is not counted. The exact classification rules are in #561.
- **Run and failure, Claude** (`Bash` and `PowerShell` tools): a run is a call with a matching `tool_result`. `is_error == true` is a failure; a missing or false `is_error` is a success.
- **Run and failure, Copilot** (`bash` and `powershell` tools): a run is a `tool.execution_complete` with an explicit boolean `success`; `success == false` is a failure, and a missing `success` means it is not a run. **Not confirmed:** whether a non-zero exit of the command sets `success == false` is not shown for Copilot (in the owner's history 57 of 6,376 shell completions were `false`: 42 `denied`, 2 `rejected` and 13 `failure`, and the result carries no exit code). Until #561 shows it, this metric is "not available" for Copilot.
- **Not a run, for either CLI:** a refused call (a permission denial); an interrupted call (an interrupt marker, or an abort before the result); a background or async launch (Claude: `run_in_background`; Copilot: `mode` `async`, or a result that carries `shellId`); and the follow-up calls `read_*`, `write_*`, `stop_*` and `list_*`. Tool output is never parsed to recover an exit code.
- **Interpretation of ADR-0021 item 7.** This is an interpretation of ADR-0021 item 7, not a settled fact: a category from a fixed list is not a tool argument. It differs from the Name fields (see Schema check): a name is copied verbatim from the transcript, while a category is chosen from a fixed list and keeps no part of the command text. The owner, or #543's item-5 AI-assisted review, confirms this interpretation before anything is stored.
- **Source:** Claude transcript and Copilot session state (tool use and tool result rows; inventory sections for both).
- **Granularity:** session, per period.
- **Dimensions:** session, repository, week, task type, harness version. No prompt: a run belongs to a session and a day.
- **Unit:** % and counts.
- **Minimum:** 100 runs per category, per source and week, for a percentage (the rule of "Usage metrics over time"). Below that, the counts only.
- **Stored fields:** `source`, `sessionId`, `day`, `projectHash`, `saltId`, `commandCategory`, `allowlistVersion`, `runs`, `failures`.
- **Store and gate:** its own record kind, build and test outcomes, under its own consent (`build-test-outcomes`, independent of history; not a contribution row). Stored in `outcomes/`, kept for the period the user sets, by default 12 months (ADR-0021 amendment of #879). Nothing is stored until the store of #252 exists, that consent is given and the interpretation above is confirmed; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs report a failure differently, and the Copilot rule is not confirmed.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** only categories in the list count. A failure can be the test doing its job (red before green). A chained command counts once, under its first recognised part, so a test failure in `build && test` counts as build. A timeout is `is_error` for Claude and counts as a failure, because the output is never parsed.
- **Anti-gaming:** a lower rate is not better. Skipping tests or builds lowers it and makes the work worse.

### Parallel tasks

- **Formula:** per source. (a) **Per week:** over the week's active hours, the median and the maximum of the number of distinct repositories with activity in that hour. (b) **Per session:** the maximum number of other sessions of the same source that were active during it; over a week, the median of the sessions' values. (c) **Per week, from the stored numbers:** for the last complete ISO week, per source, the median and maximum of the daily numbers of (b), with "n days" as the sample; earlier weeks are not shown or compared, and the days are never listed, charted or set side by side (ADR-0021 amendment of #621).
- **Terms:** "active" means an activity window, not an open session (#256): an idle session is not active. An activity window is a run of activity rows of one session, its main agent and its subagents together, that are at most 5 minutes apart (see [Where a session's time went](#where-a-sessions-time-went)). "Active during one session" is read as during that session's activity windows: (b) is the number of different other sessions of the same source with an activity window that overlaps one of this session's windows, and windows that touch count. A repository is a `projectHash`. Branch names are never stored. (a) is not built yet: it is built when a screen needs it (owner decision of 2026-12-29, #256).
- **Source:** #256; session timestamps (inventory sections for both CLIs).
- **Granularity:** week (a), session (b), week (c).
- **Dimensions:** session, repository, week. No prompt: parallel work spans a session, not one prompt. No task type and no harness version: parallel work spans several sessions at once, which can have different task types and versions, so it has no single value for either. (c) has the dimension week only.
- **Unit:** repositories (a), other sessions (b), other sessions (c).
- **Minimum:** (a) 5 active hours in the week (an active hour has any activity window of that source); (b) 5 sessions; (c) 3 days.
- **Stored fields:** (b) `source`, `day` and `maxParallelTasks`, one number per source and day, as the Developer insights schema check defines it; (a) none. The weekly figure from the stored numbers is (c). No calendar and no trend of working days is built on them (ADR-0021 amendment of #621).
- **Store and gate:** (b) a count record under the consent for parallel sessions; (a) computed at read time from the transcripts still present, not stored, because an hourly activity mask would record the user's working hours. (b) is not stored until its store exists and that consent is given (ADR-0021 amendment of #621); lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** long idle sessions do not count as active. It is counted per CLI, so working in Claude and Copilot at the same time is not counted as parallel work. Only sessions whose transcript is still there are counted, so an older session can show fewer than there were, also 0. A resumed or forked session holds a copy of earlier rows and can overlap the session it came from. A tool call that writes no row for more than 5 minutes splits a window, so two long builds side by side can be missed.
- **Anti-gaming:** more parallel work is not better or worse. It is a description.

### Where a session's time went

- **Formula:** for each agent of one session, the gaps between its activity rows in time order, each counted as one of five parts by what the agent was doing before the gap. The main agent's span runs from the first prompt to its last row, a subagent's from its first row to its last. For each gap the first line that fits decides (the table under Terms). The five parts add up to the span. A subagent has no user's turn.
- **Terms:** activity rows are a human prompt, an assistant row or event, a tool call and its result, a message from another agent or a finished background task, and the same rows of a subagent. Hook and other attachments, `system` rows, titles and Copilot's `session.*`, `hook.*`, `permission.*` and `assistant.turn_end` events are not activity. A row without a time takes that of the row before it. A gap across a report turn is in no part and not in the span. A turn has ended after Copilot's `assistant.turn_end` or `abort` of the main agent, and after a Claude `turn_duration` row, an interrupt marker, or an assistant row with no open call whose `stop_reason` is not `tool_use`. Claude writes one answer as several rows: a turn does not end between two rows of one answer. An open call closes with its result, at an abort or interrupt, and at a prompt that was not sent while the agent worked. For a subagent's call these are the main agent's abort, interrupt or prompt, and they apply only to a call that never gets a result: a call with a result survived, for example in a background subagent, and closes with that result. A surviving background subagent whose call has no result yet counts as live only through its rows of the last 5 minutes until it writes the result. An agent without a span (the main agent without a prompt) has no value ("not available").

  | Line | What was going on before the gap | Part |
  |---|---|---|
  | 1 | Between the end of a turn and a prompt that has a reply time (see "User reply time per prompt") | user's turn |
  | 2 | The gap ends at a prompt that was not sent while the agent worked and has no reply time | other |
  | 3 | Only a question or a plan approval is open (`AskUserQuestion`, `ExitPlanMode`, `ask_user`, `exit_plan_mode`) | user's turn |
  | 4 | A recorded permission wait (its duration is not read yet, #560) | blocked |
  | 5 | Only subagent calls are open | waiting on subagents |
  | 6 | Another tool call is open, or the model is answering | working |
  | 7 | The turn had ended and a subagent had an activity window or an open call | waiting on subagents, the rest of the gap is line 8 |
  | 8 | Anything else, for example a background command | other |

  **Activity window:** activity rows at most 5 minutes apart. **Live state** of a session, judged with the clock; the first line that fits decides: not listed when the last activity row is more than 60 minutes ago or a Copilot `session.shutdown` follows it; "waiting on the user" when a question or plan approval is open in the main agent; "working" when the main agent has another open call or is answering; "working" when its turn ended and a subagent has an open call or had a row in the last 5 minutes; else "user's turn". The state says who is waited for, never for how long. "Blocked" is the word for permission waits only, so an open question is "waiting on the user" live and user's turn in the parts.
- **Source:** Claude transcript and Copilot session state; #254; #256.
- **Granularity:** session and subagent.
- **Dimensions:** session. No repository, week, task type or harness version, for the reason of User reply time per prompt: the parts hold the user's own time, so a cut across sessions would describe the user, not a session.
- **Unit:** milliseconds.
- **Minimum:** none, it is a sum within one session.
- **Stored fields:** none.
- **Store and gate:** not stored; worked out when the transcript is parsed, kept in memory with the session list, never written to disk, and shown for one session at a time.
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs mark turns differently.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** blocked time is "not available", and working includes the time at permission prompts: for Claude always, for Copilot until #560. Nights and breaks inside a session fall under user's turn. A computer that sleeps during a tool call counts as working. A closed Claude window stays live for up to an hour, because Claude writes no end of a session.
- **Anti-gaming:** it describes the session, not the user's responsiveness. It is not time tracking and never a target. It is never added up, charted, trended or compared over sessions.

### Events in the prompt timeline

- **Formula:** per prompt of one session, the compactions, interruptions and clarifying questions of the main agent that happened after it: an event stands under the last prompt written before it, and at the same time as a prompt under the earlier one. That says when it happened, not that the prompt caused it: a compaction by `/compact` stands under the prompt before the command. Events of a subagent or in a report turn are left out, and so is an event without a time or not after the first prompt with a time.
- **Terms:** compaction: a Claude `system` row with subtype `compact_boundary`; a Copilot `session.compaction_complete`, unless `success` is `false` or `outcome` is present and not `applied`. Interruption: as under [Interruptions](#interruptions). Question: one per call of `AskUserQuestion` or `ask_user`, also when it was cancelled; a plan approval is not one. A question marker is not the count of [Clarifying questions at the start](#clarifying-questions-at-the-start). An event holds a kind and a time, no text, id or tool argument. No event is an empty list; the list is not available when the transcript is gone or the prompt has no time.
- **Source:** Claude transcript and Copilot session state; #254; #871.
- **Granularity:** prompt.
- **Dimensions:** session and prompt, within one session.
- **Unit:** events, each with its time.
- **Minimum:** none.
- **Stored fields:** none.
- **Store and gate:** not stored; worked out from the transcript, kept in memory, never written to disk, and returned for one session at a time.
- **Privacy source:** `transcripts`.
- **Comparable across Claude and Copilot:** no. The two CLIs record these events differently.
- **Own sessions only:** yes. It is computed from the running user's own sessions on this machine (ADR-0017).
- **Caveats:** the events are recognised by each CLI's own markers. If a CLI renames one, the events are missing without any signal.
- **Anti-gaming:** an event describes the session, not the user's behaviour. It is never counted over sessions, charted or a target.

### Effort rating share

- **Formula:** per period, the rated sessions per level (Smooth, Some friction, Hard going) divided by the rated sessions. Unrated sessions are left out and are never counted as Smooth. Shown with "n of m sessions rated".
- **Source:** #257 (the user's own rating on a three-level scale).
- **Granularity:** session.
- **Dimensions:** session, repository, week, task type, harness version. No prompt: a rating belongs to a session, not to one prompt.
- **Unit:** % of rated sessions.
- **Minimum:** 5 rated sessions, per source and week.
- **Stored fields:** `source`, `sessionId`, `projectHash`, `saltId`, `rating`, `ratedAt`, `day`. `day` is the local day of the rated session's first prompt, given when the user rates, in the same local time zone as the local day of `ratedAt`. Its user is the weekly count of rated sessions. The weekly read API (#593) places a session in an ISO week by its local `day`, so a rating counts in the ISO week of `day`. The number of rated sessions (n) and the number of sessions beside it (m) both use the day of the first prompt, so n never exceeds m. This differs from [Sessions per week](#sessions-per-week), where a session counts in every week with activity.
- **Store and gate:** user-entered records (`insights/insights.db`), kept for the period the user sets after `day`, by default 12 months (ADR-0021 amendment of #879), under the effort-rating consent (`effort-ratings`) (ADR-0021 amendment of #619). Nothing is stored until the store of #252 exists and that consent is given; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** `your ratings` (a new source; see the scope rules).
- **Comparable across Claude and Copilot:** no. This is the default, and the owner kept it: a "yes" would let the Working style page show Claude against Copilot ratings.
- **Own sessions only:** yes. The rating is the user's own, about the user's own sessions.
- **Caveats:** only rated sessions count. The rating is the user's own subjective scale.
- **Anti-gaming:** the share has no better value and is never a target or a score of the user. A rating describes how a session went; rating to move the share only loses the signal (owner decision of 2026-12-20, #503).

### Repository friction signals and label

- **Formula:** per repository and source, five signals over the trailing 4 ISO weeks, each compared with the user's own median across their repositories, and a label from those comparisons. The rule is in [Repository friction label rule](#repository-friction-label-rule).
- **Source:** metrics 3, 5, 8 and 10 above, and the interruptions of "Session counts".
- **Granularity:** repository, week.
- **Dimensions:** repository, week, task type, harness version. No prompt and no session: the label is about a repository.
- **Unit:** a label ("More friction", "Much more friction", each shown with the basis "vs your median repository") and the signals behind it.
- **Minimum:** the sample of the label rule (at least 10 sessions, 5 rated sessions and 3 qualifying repositories of the same source), plus each signal's own minimum.
- **Stored fields:** `source`, `projectHash`, `saltId`, `label`, `mainCause`, `since`, `ruleVersion`.
- **Store and gate:** derived records (`insights.db`). No consent of the ADR-0021 amendment covers this label, so it is not stored until a later amendment gives it a lawful basis; lawful basis: per the ADR-0021 amendment that gives this kind a basis (#543 or later).
- **Privacy source:** depends on its signals: `transcripts`, `your ratings` and `classification by your own CLI`.
- **Comparable across Claude and Copilot:** no. Each source has its own signals, baselines and label.
- **Own sessions only:** yes. The baseline is the user's own median, never another person's.
- **Caveats:** it inherits every caveat of its signals. Few repositories mean little data.
- **Anti-gaming:** it describes friction in a repository, never the user. It is not a ranking and never a target. Its words and its main cause name the repository or its setup, never the user (owner decision of 2026-12-20, #503).

### Repository friction label rule

These are starting values. A later small change to this page can tune them, and the rule is versioned (`ruleVersion`), like the label set of #259. The thresholds are observation-based (rule 1 of "Rules for every metric") and are revisited once the store holds data; until then they are a prompt to look.

- **Per source.** Signals, baselines and labels are computed per repository and per source. Claude and Copilot values are never pooled or compared.
- **Signals**, per repository and source, over the trailing 4 ISO weeks. Each has its own minimum in the window and an absolute floor:

  | Signal | Definition | Own minimum in the window | Absolute floor |
  |---|---|---|---|
  | Corrections | metric 5: `10 x corrections / labelled prompts` | 30 labelled prompts | 1 per 10 prompts |
  | Build and test failures | metric 8, pooled over the `build` and `test` categories only (not `lint` or `install`) of that repository and source: `sum(failures) / sum(runs)` | 100 runs | 5% (the warning level of Tool failures on Home) |
  | Friction ratings | metric 10: `(Some friction + Hard going) / rated sessions` | 5 rated sessions | 20% |
  | Interruptions | `10 x interruptions / user turns`, both as defined under "Session counts" | 30 user turns | 0.5 per 10 prompts |
  | Permission waits | metric 3, `10 x permission waits / prompts in sessions that write permission events` (Copilot only) | 30 prompts in sessions that write permission events | 1 per 10 prompts |

- **A signal below its own minimum is dropped** for that repository and window. It is not a zero and cannot raise or lower a label.
- **Baseline:** for each signal, the user's own median across their repositories of the same source that meet that signal's minimum. If fewer than 3 repositories meet it, the signal has no baseline and is dropped. Never another person's.
- **Minimum sample:** at least 10 sessions and at least 5 rated sessions in the repository over the window, at least 3 qualifying repositories of the same source, and at least one signal that is not dropped. Below that: "too little data" with what is missing, and no label.
- **Ratio:** a signal's ratio is `value / max(median, floor)`. A median of 0 therefore never gives an infinite ratio, and a value at or below the floor never counts as more friction.
- **Floors are not targets.** A floor only stops a small value from counting as more friction; it is never shown as a target or as a value to reach (owner decision of 2026-12-20, #503).
- **Thresholds:**
  - "More friction": at least one signal at 1.25 times or more.
  - "Much more friction": at least one signal at 1.5 times or more, or two signals at 1.25 times or more.
  - The label is a text badge with an icon. Warning level at most, no red (it keeps "No red for the failure rates").
- **Main cause:** the signal with the largest ratio `value / max(median, floor)`. On a tie, a fixed order: ratings, corrections, build and test, interruptions, permission waits.
- **Stability:** a label changes only after the new state has held for 3 consecutive ISO weeks.
- **Salt:** after a salt change (`saltId`), the history restarts and the label starts from no label.

### Developer insights schema check

This lists what the metrics above need from the ADR-0008 and ADR-0021 record schemas, so that the store (#252) and the readers (#254, #256, #257) can add what is missing before the metrics ship. Fields that the schemas lack:

| Field | Type | Needed by | Carried on, and how it adds up | Status |
|---|---|---|---|---|
| `questionsBeforeFirstEdit` | count | Clarifying questions at the start | the count record of the day of the question-tool calls that came before the session's first edit; an earlier day's record is revised when the first edit lands on a later day; a session adds up as a sum | missing; add in #884 |
| `searchesBeforeFirstEdit` | count | Searches before the first edit | the same, for search tool calls; sum | missing; add in #884 |
| `hadEdit` | flag | metrics 6 and 7 | the count record of a day with an edit tool call; any | missing; add in #884 |
| `maxParallelTasks` | count | Parallel tasks (b) | one number per source and day in its own count record: the highest value of metric 9(b) among the sessions active on that day, each counted over that day's part of the session: the most other sessions of the same source that were active during one session. 0 means no other session. It is not the number of sessions active at one moment. | missing; add in #884 |
| `interruptions` | count | the interruptions signal of the label | that day's interruptions as "Session counts" defines them; sum | missing; add in #252, #254, #255, #256 or #257 |
| `promptId`, `promptIndex`, `contextTokens`, `permissionWaits` | id, count, number, count | metrics 1 and 3 | per-prompt record | missing; add in #252, #254, #255, #256 or #257. `permissionWaits` is filled for Copilot (#870) and Claude (#869), and `null` where the transcript cannot show the count |
| `agentWorkingMs` | number | Agent working time per prompt | none | not stored (ADR-0021 amendment of #619) |
| `day`, `correction`, `labelVersion`, `confidence` | date, flag, text, number | Corrections per 10 prompts | derived record per prompt | missing; add in #259 (the correction labels) |
| `rating`, `ratedAt`, `day` | enum, time, local date | Effort rating share | user-entered record per session | missing; add in #252, #254, #255, #256 or #257 |
| `label`, `mainCause`, `since`, `ruleVersion` | enum, enum, date, text | the repository label | derived record per repository and source | missing; add in #252, #254, #255, #256 or #257 |
| `source`, `sessionId`, `projectHash`, `saltId` | text, text, opaque id, opaque id | every per-prompt, rating, label and outcome record | carried by the record itself, because the consents are independent and a record must not rely on a join with another kind | missing on these record kinds; add in #252, #254, #255, #256 or #257 |

A count record of metrics 6 and 7 exists once per (source, session, day), and the number of metric 9(b) once per (source, day). `interruptions` is on the day contribution row, once per (source, session, day): where a day has several contribution rows, it goes on the row that #69 designates and is null on the others (null is not 0).

The **build and test outcomes** record kind is new: `source`, `sessionId`, `day`, `projectHash`, `saltId`, `commandCategory`, `allowlistVersion`, `runs`, `failures`. It is not a contribution row and is not under "keep usage history". Missing; add in #561 (the classifier and the outcomes record, which its acceptance criteria write). It stores a category from a fixed list and never a command, subject to the interpretation of ADR-0021 item 7 under Build and test failure rate by command category.

**Consent-text impact.** This page changes no consent text and decides no consent scope. The questions and searches before the first edit, whether an edit happened, the most parallel sessions and the stored corrections have consents of the ADR-0021 amendment of #621, and their texts have to say so. `interruptions` is covered by no consent of the ADR-0021 amendment. Only if a later amendment names a consent for it does that consent's text have to say so, with a new `textVersion` and a new question for that kind (decision 6 of the amendment). Build and test categories belong to the `build-test-outcomes` consent's own text, effort ratings to `effort-ratings`, and per-prompt records to `prompt-records`.
