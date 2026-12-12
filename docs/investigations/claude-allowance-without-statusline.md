# Investigation: reading the Claude allowance without a status line script

- Status: Complete
- Date: 2026-12-12
- Issue: qvotaxon/ai-session-stats#435
- Follow-up: qvotaxon/ai-session-stats#436 (blocked by this issue), qvotaxon/ai-session-stats#438 (external blocker)
- Scope: findings only. No product code changes.

## Question

Session Insights reads the Claude allowance (used percentage and reset time of the five-hour and seven-day limits) through a `statusLine` command that runs `claude-statusline.ps1` from the install folder. Can it get the same data without that command? If so, the script and the surface it adds (a script that Claude Code runs on every status line update, outside its own permission rules) could go.

## Method

- Read the official Claude Code and Agent SDK documentation and the Claude platform documentation on 2026-12-12. Every claim below names its page. A page that was only partly read is marked. "Not documented" means "not found in the sections read".
- Looked at the maintainer's own Claude Code transcripts (Claude Code 2.1.302) for rate-limit fields, reading only the field names and shape, no content. This is an observation of one machine, not documentation.

## Findings

### 1. Status line input: documented, and the source in use today

Page: <https://code.claude.com/docs/en/statusline.md>

- `rate_limits.five_hour.used_percentage` and `rate_limits.seven_day.used_percentage`: "Percentage of the 5-hour or 7-day rate limit consumed, from 0 to 100". `resets_at`: "Unix epoch seconds when the 5-hour or 7-day rate limit window resets".
- Present only in some cases: "`rate_limits`: appears only for claude.ai Pro, Max, and Ultra subscribers, or behind a Claude apps gateway that sets a spend limit for you. Even then, it appears only after the first API response in the session. Each window (`five_hour`, `seven_day`, `spend_limit`) may be independently absent, and Claude Code drops a window once its `resets_at` time passes."
- The status line also updates when a window reaches its `resets_at` time.
- Read passively: Claude Code runs the command. Documented, with an example.

### 2. Hook inputs: no allowance data

Page: <https://code.claude.com/docs/en/hooks.md> (the PostCompact and PermissionDenied schemas were not read in full)

- The common fields (`session_id`, `transcript_path`, `cwd`, `permission_mode` and others) hold no rate-limit field.
- `StopFailure` has an `error` that can be `rate_limit`, and Notification has `quota_auto_resume_*` types. Neither carries a percentage or a reset time.
- The token and cost fields on some events are per session or per subagent, not the plan allowance.

### 3. OpenTelemetry: no allowance data

Page: <https://code.claude.com/docs/en/monitoring-usage.md> (read in sections, not end to end)

- The metrics are counts, cost, tokens and active time. The `claude_code.api_error` event has `status_code`, so a 429 is visible, but there is no utilisation or reset time.

### 4. CLI output and `/usage`: not usable from outside

Pages: <https://code.claude.com/docs/en/headless.md>, <https://code.claude.com/docs/en/cli-reference.md>, <https://code.claude.com/docs/en/commands.md>, <https://code.claude.com/docs/en/costs.md>

- `claude -p --output-format json` gives cost and session fields. `stream-json` has a `system/api_retry` message whose error can be `rate_limit`. No allowance fields are documented.
- `/usage` shows "plan usage limits", but it is an interactive command. The headless page does not list it among the commands that work with `-p`, so `claude -p "/usage"` is not a documented route.
- The costs page says `/usage` can fail because "the usage endpoint is rate limited". That argues against any polling.

### 5. Agent SDK: documented, but only for an app that runs its own sessions

Pages: <https://code.claude.com/docs/en/agent-sdk/python.md>, <https://code.claude.com/docs/en/agent-sdk/typescript.md>

- Python `RateLimitEvent` with `rate_limit_info`: `status`, `rate_limit_type` (`five_hour`, `seven_day` and others), `utilization` ("Fraction of the rate limit consumed (0.0 to 1.0)") and `resets_at`. It is "Emitted when rate limit status changes", so it is an event on change, not a steady value.
- TypeScript `SDKRateLimitEvent` (`type: "rate_limit_event"`), "Emitted when the session encounters a rate limit", with different field names than Python and no window type.
- TypeScript `SDKUsageReport`, carried as `usage_report` on the answer to a `/usage` prompt. Marked "experimental: its shape may change", and only attached when the session uses a claude.ai credential, the plan type is known and the account is not on usage-based billing. The documentation does not say which `kind` matches the five-hour window.
- These events exist only in sessions that the app itself starts through the SDK. They do not show the allowance of the user's own Claude Code sessions unless the app starts a session of its own. That needs the user's claude.ai credential, a new package (which needs the owner's approval) and requests to an endpoint that is itself rate limited.

### 6. Local files: nothing documented

Page: <https://code.claude.com/docs/en/claude-directory.md>

- `stats-cache.json` holds "Aggregated token and cost counts shown by `/usage`", not the allowance. The costs page says `/usage` shows bars it loaded "within the past 60 minutes", so some cache exists, but no file or format is documented.
- Observed in the maintainer's own transcripts (Claude Code 2.1.302, not documented): an assistant entry that records a failed API call can carry `apiErrorParams.rate_limit_info` with `status`, `resetsAt`, `rateLimitType` and overage fields. It was seen only with `status: "rejected"`, that is, once the limit had been hit. It has no percentage. The transcript format is internal and may change (see `ai-usage-data-inventory.md`), so this cannot replace the status line. At most it could confirm a reset time after a limit was hit.

### 7. Public APIs: nothing for subscriptions

Pages: <https://platform.claude.com/docs/en/manage-claude/usage-cost-api>, <https://code.claude.com/docs/en/costs.md>

- The Usage and Cost API needs an Admin API key, covers Console (API) organisations and reports API tokens and cost, not a Pro or Max allowance.
- The Enterprise Analytics API reports per-user usage and cost. A plan allowance percentage or reset time is not described.
- The Rate Limits API is listed for API organisations. It was not read.

## Summary

| Source | Allowance (percentage and reset)? | How it is read | Status |
| --- | --- | --- | --- |
| Status line input | Yes, for Pro, Max and Ultra | Passive, Claude Code runs the command | Documented |
| Hook inputs | No | Passive | Documented, not present |
| OpenTelemetry | No (a 429 status only) | Passive, when enabled | Documented, not present |
| CLI JSON, `/usage` | No; `/usage` only interactively | — | `-p "/usage"` not documented |
| Agent SDK | Yes, for sessions the app starts itself | The app runs a session | Event documented; usage report experimental |
| Local files | Only a reset time after a rejection, no percentage | Passive | Not documented, internal |
| Public APIs | No for subscriptions | — | Not documented |

## Recommendation

Keep the status line. It is the only documented, passive source of the allowance for the user's own Claude Code sessions. Every alternative is either missing the data, undocumented, or needs the app to start its own Claude sessions with the user's credential and a new package, which adds more surface than it removes.

So #436 goes ahead as written: harden the status line integration (opt-in deny rules, a drift check, and the managed-settings section for administrators). Check this again when Claude Code documents a passive allowance feed outside the status line, for example in hooks or OpenTelemetry. #438 tracks that: it is labelled `blocked:external`, so the weekly external-blockers workflow compares its `Watch for` line with new Claude Code releases and reports a match.

Privacy (ADR-0017): every source considered here is the running user's own data. None of them was adopted, so nothing about what the app reads or stores changes.
