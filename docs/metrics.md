# Metrics

This page defines every figure that Home and the MSDC harness page show: what it means, how it is computed, and its threshold, or an explicit statement that none applies. The UI follows this page and nothing else: a colour, a badge or a comparison that is not defined here does not exist. The design rules for showing them are in [design-system/components.md](design-system/components.md) (KPI tile, Meter) and [design-system/patterns.md](design-system/patterns.md#honest-metrics).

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
| Sessions, Evidence records (per version) | Harness | none |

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
- **Computation:** the sum of the total tokens (input, output, cache read and cache write; reasoning tokens are part of output and are not added again) of every indexed session (`TotalTokens`). Shown compact ("2M").
- **Threshold:** none. A plain count that is neither good nor bad. No comparison.

### Tool failures

- **Meaning:** how many tool calls failed, and what share of all tool calls that is. Part of the baseline is normal: denied actions and command errors count as failures.
- **Computation:** failures = the sum of the failed tool calls of every indexed session (`ToolFailures`); calls = the sum of all tool calls (`ToolCalls`); rate = failures / calls, all history. The tile shows the failure count as its value and the rate in its context line.
- **Threshold:** warning from 5% (the rate as shown is 5% or more), only with at least 100 tool calls. No red. Below 100 calls the tile stays neutral and says "Too little data: needs 100 calls" in the context line. Observed baseline: 2.2% (20 of 903), 2.4% (13 of 540), 5.4% (11 of 204), about 2.7% overall.
- **Status:** a warning badge "Warning: 5% or more" with an icon.

### Recent sessions rows

Each of the last three sessions by activity shows three figures. None has a threshold or a comparison.

- **Lifetime tokens:** the total tokens of that session (input, output, cache read and cache write), shown compact. "Lifetime" means the whole session, including its resumed parts, not a period.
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
- **Evidence records:** the number of indirect activation records, or else of direct invocation records, for the row. Threshold: none.
- **Tool failures:** failures / calls of the activity attributed to that version, as "failures / calls (rate)". Threshold: the same as Home's tool failures, warning from 5% with at least 100 tool calls in that row, no red. A row that is warned shows the text inside a warning badge with an icon. "Not attributed" shows when the row has no calls, for example for Copilot, whose general tool and hook health stays unattributed.
- **Hook failures:** the same, for hook runs: warning from 2% with at least 100 hook runs in that row, no red.

These are session-health comparisons, not a measure of how well a plugin component works. Projects, models and task difficulty differ, so no causal verdict follows from a coloured cell.
