# ADR-0026 – Count one harness activation per session start, and only from SessionStart output that carries harness evidence

## Status

Proposed (2026-12-19). Becomes Accepted when the #519 pull request merges.

## Prologue (Summary)

In the context of detecting which msdc-harness version a Claude session ran and attributing its later tool calls and hooks to that version, facing a reader that turns every SessionStart attachment into an activation, so that another plugin's SessionStart output becomes an `unknown` activation that resets attribution and one harness run is counted twice (once as `hook_success`, once in the combined `hook_additional_context`), we decided to count a SessionStart attachment only when it carries harness evidence and to merge the consecutive SessionStart attachments of one session start into one activation, superseding [ADR-0006](0006-harness-version-line-contract.md) on these two points, to achieve activation counts and version attribution that match what the harness actually did, accepting that activation counts and attribution change for existing sessions when the updated server indexes them again, that `unknown` no longer appears on a Claude activation, and that tests written to the ADR-0006 rule change with it.

## Discussion (Context)

**Background**

- [ADR-0006](0006-harness-version-line-contract.md) defines the version line `msdc-harness-version: <name>@<semver>` and how Session Insights reads it. It says that each SessionStart output stays one observation, and that an attachment holding neither the line nor a path match, for instance another plugin's SessionStart hook output, is counted as an activation with evidence `unknown`.
- `HarnessEvidence.Claude` (`apps/backend/src/Infrastructure/Sessions/HarnessEvidence.cs`), called from `ClaudeSessionReader.cs` for every `attachment` row of the main transcript file, follows that rule: any attachment with `hookEvent` `SessionStart` yields one observation of kind `activation`.
- `HarnessEvidence.Attribute` treats every timed activation as a boundary and attributes the tool calls and hooks after it to that activation's version. An activation with a null version resets attribution to unknown.
- The overview counts activations (`GetOverview.cs`, the `activations` field), and the harness views read the observations that `SessionAccumulator.cs` passes to `Attribute`.

**The two symptoms (#173)**

- Another plugin's SessionStart attachment, recorded after the harness one, becomes an `unknown` activation with a null version, and attribution after it resets to unknown (the issue's original report). The owner's first comment on #173 notes that plugin versions from 0.34.1 mostly avoid this, because the other plugin's output is usually recorded first, and that sessions from older plugin versions remain affected. For an older plugin the combined `hook_additional_context` row carries no version line either, so it becomes an `unknown` activation a few milliseconds after the `hookPath` one.
- One harness run is counted twice: once from the `hook_success` row and once from the combined `hook_additional_context` row, whose `content` bundles the context of several hooks including the harness line (the owner's scope extension on #173, 2026-12-19). A start with the harness and two other plugins installed gives four activations, two of them `unknown`, where there should be one.

**What the transcripts record (checked, not assumed)**

Measured on 2026-12-19 in the owner's local Claude Code transcripts of this repository's own sessions, not reproducible from this repository: at least 17 session starts (`startup`, `resume` and `compact`) in 9 main transcript files.

- Every start was recorded as one or more `hook_success` rows followed by exactly one `hook_additional_context` row, all with `hookEvent` `SessionStart`, on consecutive lines of the transcript with no other row between them. The `startup` and `compact` starts had three `hook_success` rows; the `resume` starts seen had one.
- The `hook_success` rows of one start share one `toolUseID` (a UUID that differs per start) and have `hookName` `SessionStart:<reason>`. The combined row has `hookName` `SessionStart` and the literal `toolUseID` `SessionStart`, so `toolUseID` does not link it to its start.
- In the two starts where it was read, each row's `parentUuid` is the `uuid` of the row before it, so the combined row points at the last `hook_success` of its start.
- Timestamps, measured in two `startup` starts: the `hook_success` rows spread over 321 ms and 411 ms, and the combined row followed the last `hook_success` after 2 ms and 3 ms. The recorded `durationMs` of single hooks reached 475 ms. The CLI version recorded on the rows was 2.1.334 in the one start where it was read.
- The `hook_success` rows also record `command`, `stdout`, `stderr` and `exitCode`. Which row is the harness hook's cannot be read from `hookName` or `toolUseID`; only its output (the version line or a plugin path) identifies it.
- The test fixtures in `HarnessReaderTests.cs` carry no `toolUseID`, `uuid` or `parentUuid`. Most separate their starts with tool rows or minutes; one test records three SessionStart rows back to back, which this decision reads as one start.

> TODO: confirm whether Claude Code CLI versions other than the one measured record the rows of one start in the same consecutive order, and whether any CLI version records only the `hook_additional_context` row (ADR-0006 keeps reading that row for such versions; the existing test covers the format, not a measured CLI).

**Requirements (from the acceptance criteria on #173)**

- A start recorded as two other plugins' `hook_success`, the harness `hook_success` and one combined `hook_additional_context` yields one activation with the harness version and no `unknown` activation.
- A session with only a `hook_additional_context` row, or only a `hook_success` with a plugin path, gives the activation it gives today.
- A session without a harness hook gives zero activations.
- Attribution of later tool calls and hooks no longer resets to unknown after another plugin's SessionStart output.
- Copilot behaviour is unchanged.

**Kept from ADR-0006**

- The first contract line whose name is the configured plugin name wins; lines for other names are ignored.
- The path regex reads `stdout` only.
- The `hook_additional_context` row is still read for the contract line.
- The evidence values `contract`, `hookPath`, `unknown`, `conflicting` and `invocation`, and the line format and its versioning rules.

**Non-goals**

- Changing the version line, its emitter in the msdc-harness repository, or the Copilot reading.
- Identifying a harness start for which no harness evidence was recorded, for instance when the plugin is disabled. Such a start stays without a version, as under ADR-0006, but is no longer counted.
- Changing how `Attribute` handles same-timestamp events, untimed activations or subagent activity.

**Options considered**

- **Keep ADR-0006 as it is.** Rejected: it is the cause of both symptoms. Every SessionStart attachment, from any plugin and in both recorded forms, stays an activation, so counts stay inflated and another plugin's output keeps resetting attribution.
- **Only skip `unknown` observations in `Attribute`, for instance those that follow a known one within a short window (#173's second suggestion).** Rejected: it hides the reset in one consumer but leaves the `unknown` activations in the observations and in the overview's activation count, does nothing about the double count of `hook_success` plus `hook_additional_context`, and needs a window length with no basis in the data.
- **Filter out SessionStart output without harness evidence, but keep one activation per row.** Rejected: it removes the other plugins' rows but still counts the harness `hook_success` and the combined row as two activations of the same start.
- **Filter out SessionStart output without harness evidence and merge the rows of one start into one activation.** Chosen.
- **Recognise the rows of one start by a time window.** Rejected: the two measured starts already disagree (321 ms and 411 ms), because the spread follows hook durations that vary per hook and per machine, so any fixed number would either split a slow start or join two quick ones.
- **Recognise them by `toolUseID`.** Not enough alone: the combined row carries the literal `SessionStart`, not the start's UUID, and the test fixtures carry none. It is kept as a secondary split, below.
- **Link the combined row through `parentUuid`.** Not chosen: it works on the measured rows, but the reader does not read the conversation tree today, the fixtures carry no `uuid`, and on the measured data it says the same as adjacency.
- **When the rows of one start disagree, let a contract line win over a path match from another row.** Rejected: the combined row repeats the harness's own text, so its contract line is not independent evidence; letting it win would silently drop ADR-0006's cross-check (a contract that disagrees with the install path gives `conflicting`) on every CLI version that writes the combined row.

## Solution (Decision)

**What counts as a harness activation (Claude)**

- A SessionStart attachment of the main transcript counts only when it carries harness evidence: a contract line for the configured plugin name (in the `stdout` of a `hook_success` row or the `content` of a `hook_additional_context` row), or a plugin-path match in a row's `stdout`. A row without either, such as another plugin's SessionStart output or a combined row without the line, contributes nothing: no observation, no boundary, no count. This replaces ADR-0006's rule that such a row is an activation with evidence `unknown`.

**One activation per session start**

- The rows of one start are one uninterrupted run of SessionStart attachment rows in the main transcript file, in file order. The run ends at any other row the reader reads. A new run also begins after a `hook_additional_context` row (it closes its start) and at a `hook_success` row whose `toolUseID` differs from that of the previous `hook_success` row in the run, when both have one. The last two rules are a guard against two starts recorded back to back, which was not observed. No time window and no `parentUuid` link is used.
- A run yields at most one observation of kind `activation`. The run is evaluated as one SessionStart output under ADR-0006's result table: the contract version is the first contract line for the configured name across the run's rows in file order; the path versions are the distinct versions the path regex finds in the `stdout` of the run's rows. So:
  - contract line alone, or with one path version that equals it: `contract`;
  - path versions alone: one gives `hookPath`, more than one gives `conflicting`;
  - a contract line and a path version that differs, or several path versions: `conflicting`, with a null version, which resets attribution as it does today;
  - neither: no observation.
- When the rows of one start disagree, only rows with harness evidence take part. A `hook_success` that carries the line and a combined row that carries the same line give `contract`; a row without evidence can neither add a version nor turn the start into `unknown`. A real contradiction between a contract line and an install path of the harness stays `conflicting`, as in ADR-0006.

The owner decided on 2026-12-19 to keep `conflicting` for such a contradiction, so that it still resets attribution as under ADR-0006. The option that lets the contract line win is rejected above.

- The observation takes the earliest timestamp among the run's rows that carry evidence, and the CLI version recorded on that row. It is untimed only when none of those rows has a timestamp. A start recorded as a single `hook_success` with a path, or a single `hook_additional_context` row, therefore gets the same observation as under ADR-0006.

**Evidence values**

- The set stays `contract`, `hookPath`, `unknown`, `conflicting` and `invocation`.
- `unknown` no longer occurs on a Claude activation, also not when the only contract line names another plugin: that start yields no observation. `unknown` still occurs on a Copilot `invocation` observation whose `skill.invoked` event has no valid `pluginVersion`.
- `conflicting` still occurs on a Claude activation, as described above.

**Copilot**

- Unaffected. A Copilot `sessionStart` `hook.end` already yields an activation only when its `output.additionalContext` carries a contract line for the configured name, and the `skill.invoked` observations stay as they are.

**What we will not do**

- We will not use a time window to decide which rows belong to one start.
- We will not count a SessionStart output without harness evidence as an activation, on either surface.
- We will not let a row without evidence end or change the version of a start.
- We will not change the version line, its reading rules kept above, or `Attribute`'s handling of same-timestamp, untimed and subagent events.

## Consequences (Results)

- Positive: one harness start is one activation, so the overview's activation count and the harness views count harness starts instead of SessionStart rows.
- Positive: another plugin's SessionStart output and a combined row without the version line no longer reset attribution, which also repairs attribution for sessions of plugin versions before 0.34.1.
- Negative: activation counts in the overview and version attribution change for existing sessions. The session index is held in memory and re-parses every transcript when the server starts, so the change shows on the first index build after the update; no stored data is migrated.
- Negative: a session in which the harness ran without leaving evidence, or did not run, shows no activation where it showed `unknown` ones, so the overview no longer shows that SessionStart hooks ran without harness evidence.
- Negative: grouping depends on Claude Code recording the rows of one start consecutively in the main transcript. If a CLI version interleaves other rows, the start splits into more than one activation again (counts too high, never a wrong version).
- Negative: existing tests in `HarnessReaderTests.cs` assert the ADR-0006 rule and change with this decision: the `unknown` observations for another plugin's path (three SessionStart rows back to back now form one start with one `hookPath` observation) and for a line naming another plugin (now no observation), and the `unknown` activation of a resume without evidence, after which the tool calls now stay with the previous version. Two more change with it: `Claude_ignores_unknown_harness_keys_and_a_name_that_only_starts_like_the_plugin` (a line naming `msdc-harness-x` now gives no observation) and the last assertion of `Claude_ignores_a_line_quoted_outside_session_start_output` (a SessionStart attachment of an unread type, with no evidence, now gives no observation). The owner confirmed all of these on #173 (2026-12-19) and that they may change in the #519 pull request.
- Follow-up: update `docs/api-contract.md` (harness evidence section, which still describes `unknown` activations and cites ADR-0006) and correct the Harness page text on what resets attribution (a UI change, tracked in #521). Owner: the #519 pull request for the contract, #521 for the page.
- Follow-up: once this ADR is accepted, update the reference to ADR-0006 in `HarnessEvidence.cs`. Owner: the #519 pull request.
- Follow-up: if a Claude Code CLI release changes how SessionStart rows are recorded (order, `toolUseID` or `hookName`), recheck the grouping rule. Trigger: a session whose activation count is higher than its number of starts.
