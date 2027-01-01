# ADR-0008 – Local persisted snapshot store for usage trends

## Status

Accepted (2026-12-19)

## Prologue (Summary)

In the context of usage trends that must outlive CLI transcript retention (#66), facing crash safety for a Scheduled Task that can be killed mid-write, the size after a year, the small grouped queries of #70, #72 and #77, uninstall behaviour and owner approval for new packages, we decided for contribution JSON-lines files, one per month, under `snapshots/YYYY-MM.jsonl` with atomic temp-and-replace writes, to achieve a store that needs no new package, stays human-readable and confines a corruption to one month, accepting more rows than daily rollups, a store that grows until the user clears it, and no history older than the CLIs' own retention.

_Prologue added when this record was converted to the Alexandrian template (#102). It restates the record below and changes no decision._

## Discussion (Context)

Trends need data that outlives CLI transcript retention (#66). Claude Code deletes old
transcripts after `cleanupPeriodDays` and Copilot CLI session state is likewise transient, so a
dashboard that reads only the live transcripts cannot show usage over weeks or months once those
files are gone. Session Insights already keeps small JSON files under
`%LOCALAPPDATA%\SessionInsights` (`token`, `excluded-sessions.json`, `settings.json`,
`claude-allowance.json`, and the `reports/` tree), resolved through
`SessionInsightsOptions.ResolveDataRoot()` and used by `ExcludedSessionsStore.cs:27`,
`TerminalSettingsStore.cs:28` and `ReportCoordinator.cs:345`. None of these is a time-series store.

The consumers of this store are:

- **#70** (overview trends): weekly series of tokens by type, sessions, tool calls and tool
  failure rate, skill, agent and subagent usage, harness-in-effect share, and cost only when
  paired with delivered work. Filters by source, project and date range. Claude and Copilot are
  shown side by side and never summed when not comparable.
- **#72** (harness page): per-harness-version aggregation of sessions, attributed tool calls, tool
  and hook failure rate, skill and agent invocations, first and last seen date, and sample size,
  with Claude and Copilot kept separate.
- **#77** (cost vs delivered work): cost next to delivered story points per team per sprint, with
  cost never shown without delivered-work data, and Claude and Copilot never summed unless
  `docs/metrics.md` declares them comparable.

All three read, not write. The queries are small: group contribution rows by day,
week, source, project and harness version. There is no need for ad-hoc SQL, joins across large
tables, or sub-second query latency over millions of rows. A single developer machine produces at
most a few sessions a day.

Any store must weigh crash safety (the server is a Scheduled Task that can be killed mid-write by
logoff, update, or `Quit Session Insights`), size after one year, the query needs above, backup and
uninstall behaviour (the uninstaller deletes the whole data root, per `README.md:62`), and package
approval (new NuGet dependencies require owner approval).

### Options

#### 1. Contribution JSON-lines files, one file per month

`snapshots/YYYY-MM.jsonl`, one JSON object per metric contribution, keyed by stable source,
session and contribution identity. Daily aggregates are derived at read time. A month is updated by
reading its file, reconciling contributions as described below, and writing it once.

- Crash safety: write to `YYYY-MM.jsonl.tmp` and atomically replace. This is new code: the
  existing stores (`ExcludedSessionsStore.cs:49`, `TerminalSettingsStore.cs:54`,
  `ReportCoordinator.cs:347`) write in place with `WriteAllText`, and only `claude-statusline.ps1`
  (lines 55-61) uses temp-and-replace. A torn
  line is isolated to one month and one day; the reader skips malformed lines and logs.
- Size: proportional to the number of contributions, not daily combinations; this is larger than
  daily rollups and depends on transcript activity. Measure a representative year before
  implementation; monthly sharding bounds each rewrite.
- Query: read the relevant month files, parse lines, group in memory. Trivial for a year of data.
- Backup/uninstall: plain text files under the data root; copy to back up, removed on uninstall
  with everything else. Human-readable and diffable.
- Package: none. Uses `System.Text.Json` and `IFileSystem`, matching the existing stores' JSON
  and file-system abstraction (not their in-place write).

#### 2. SQLite through `Microsoft.Data.Sqlite`

A single `snapshots.db` with one table keyed by the tuple above.

- Crash safety: WAL mode and transactions give strong guarantees, but a native SQLite binary is
  shipped per runtime and a corrupt database is opaque to inspect or repair by hand.
- Size: compact, with indexes; comparable to or smaller than option 1 at this scale.
- Query: SQL grouping is convenient, but the required queries are simple grouped sums that in-memory
  LINQ handles without a query engine.
- Backup/uninstall: a single binary file; backup must copy the WAL/SHM siblings too. Removed on
  uninstall. Not human-readable.
- Package: adds `Microsoft.Data.Sqlite` (and its native asset), which needs owner approval and
  enlarges the self-contained `win-x64` publish. Disproportionate to the query needs.

#### 3. One JSON file rewritten on every change

`snapshots.json` holding the full array, rewritten whenever a day changes.

- Crash safety: the same atomic temp-and-replace pattern works, but every write rewrites the entire
  history.
- Size: the whole year lives in one file; rewrite cost grows with total history, not with the day
  being changed.
- Query: load all, group in memory. Fine to read, wasteful to write.
- Backup/uninstall: one text file; same as option 1 but coarser.
- Package: none.

## Solution (Decision)

Adopt **option 1: contribution JSON-lines files, one file per month**, under
`snapshots/YYYY-MM.jsonl` in the data root resolved by `SessionInsightsOptions.ResolveDataRoot()`.

- The store reuses the existing `IFileSystem` abstraction and `System.Text.Json`, and adds a `Lock`
  gate for concurrent writes. Writes go to a `.tmp` sibling and atomically replace the target, so a
  kill mid-write leaves the previous file intact. The existing stores do not do this (they write in
  place), so the temp-and-replace write is new code in this store, not a reused pattern.
- The unit of storage is a **metric contribution** from a source event or a stable source-defined
  usage unit, not a session/day total. Its identity is independent of attribution and measures.
  Readers derive per-session/day aggregates by summing each distinct contribution once.
- **Overlap-aware reconciliation.** Upsert by the stable identity below, not by a recomputed
  aggregate. Leave unseen contributions untouched, replace an observed contribution only with a
  trustworthy revision of that same unit, and insert newly observed contributions once. For example,
  after contributions 10 and 20 are stored, a partial read of 20 and new 15 retains 10 and totals
  45; repeated reads remain 45. Cumulative source values must be reconciled as revisions of the
  same unit, not added as independent deltas.
- **Attribution reconciliation.** Harness evidence, version and other grouping fields are mutable
  attributes, not identity. A partial read or missing evidence must not downgrade previously
  observed attribution. When complete, authoritative evidence establishes a correction, replace
  the old attributes on the same contribution, including corrections to unknown; do not retain
  another copy in the old group. Without sufficient evidence retain the last known attribution and
  mark it uncertain rather than infer a correction. Queries sum the contribution only in its current
  group.
- A source adapter must establish identities that survive rereads and partial pruning, and
  distinguish trustworthy revisions from incomplete observations. It must not use a line offset,
  mutable attribution, or a hash of prompt/response content as identity. If it cannot establish
  identity or revision completeness for a source, do not claim exact deduplication or pruning
  safety for that data: leave previously stored values intact and surface the coverage limitation.
- Reads load the month files in the requested range and group in memory. This covers #70, #72 and
  #77 without a query engine.
- Rows are grouped by month file only; a day's rows are confined to one file, bounding every
  rewrite.

### Record schema

Each JSON-lines row is one metric contribution, assigned to the month of its `day`.

Key fields (identity of the row):

- `source` — `claude` or `copilot`.
- `sessionId` — the CLI's opaque session identifier (not a path or name).
- `contributionId` — a stable opaque identifier within the source and session, based on a
  source-provided unit identity and its metric kind. Adapters must verify its uniqueness and
  stability; do not fabricate one from mutable data or assume every source supplies one.

Grouping and provenance fields (not identity):

- `day` — local date, `YYYY-MM-DD`.
- `projectHash` — a salted, non-reversible hash of the project path (never the path itself).
- `model` — model identifier as reported by the CLI.
- `harnessEvidence` — how harness use was observed: `activation` (Claude hook-path activation,
  `HarnessEvidence.cs:36-37`), `invocation` (the only kind Copilot produces, lines 40-43), or
  `none` (no harness observed). Stored separately from the version so "no harness" and "active,
  version unknown" stay distinct.
- `harnessVersion` — the detected harness version, or null when unknown. Null with `activation` or
  `invocation` means active with unknown version; `none` always carries null.
- `cliVersion` — the CLI version the data was read from (the transcript format is internal, so the
  version is recorded for provenance).
- Attribution confidence and revision provenance — sufficient to distinguish an incomplete read
  from authoritative evidence for a correction. If a correction changes the day or month, move
  the contribution without leaving a second query-visible copy; cross-month moves need an atomic
  recovery protocol before they are supported.

Measure fields (the contribution's values, summed only once):

- Tokens by type: `inputTokens`, `outputTokens`, `cacheReadTokens`, `cacheWriteTokens`, and
  `reasoningTokens`. Reasoning is a subset of output and must not be added again to totals
  (`TokenUsage.Total`, `SessionMetrics.cs:22-23`).
- Cost, one nullable field per unit, because Copilot reports premium requests and nano-AIU
  (`CostInfo(PremiumRequests, NanoAiu)`, `SessionMetrics.cs:63`), not dollars: `costUsd`,
  `costPremiumRequests` and `costNanoAiu`. Each is null when that unit has no source, so no unit is
  converted into another or lost, and units are never summed across each other. `costLabel`
  (`reported`, `estimated`, or `tokens-only`) lets a consumer honour "cost never shown alone" and the
  comparability rule in `docs/metrics.md`.
- `toolCalls`, `toolFailures`.
- `skillInvocations`, `agentInvocations`, `subagentInvocations`.
- `hooks` and `hookFailures`: the total and the failed count, so #72 computes the failure rate as
  `hookFailures / hooks`, as `HarnessPage.tsx:85` does (`HarnessActivity` carries both).

A session count is derived by counting distinct `sessionId` over the rows in range; it is not
stored, since a per-row count cannot be summed.

A `schemaVersion` integer accompanies each row so the shape can evolve without reinterpreting old
files.

### Delivered work

Delivered story points are measured per team per sprint (#77), not per session, day or model, so
summing them from these rows would double count. They are not a field here. They belong in a
separate small store keyed by `(team, sprint)` holding `deliveredPoints` and `deliveredLabel`,
written by whichever feature supplies the delivery signal and joined to cost at read time. Until
that signal exists nothing is stored, so #77 shows "no delivered-points data" rather than a bare
cost. The exact shape of that store is left to #77.

### Project hash salt

`projectHash` uses a salt so a path cannot be recovered by hashing guesses. The salt is a random
value generated once and kept in the data root, outside the month files (for example
`snapshots/salt`). If it is lost or regenerated the same project hashes differently and its history
splits into a new project. Whether the salt must be recoverable, and how that stability is
guaranteed, is an **open question** for implementation.

### Never stored

The store records only metric counts, costs and the identifiers and attributes above. It **never**
stores prompt or response text, tool arguments or tool output, file contents, file paths or project names (only the
salted `projectHash`), session recaps, message content, usernames, machine identifiers, or any
Claude or Copilot credentials or API-credit balances. This keeps ADR-0001's metrics-only boundary
intact for the persisted copy.

### Retention policy

Default: **keep forever.** The store retains contributions through corrections and is never
auto-pruned, because its purpose is to outlive transcript retention. The user can clear it from Settings,
which deletes the `snapshots/` directory; the uninstaller removes it with the rest of the data root
(`README.md:62`). No time-based auto-deletion is added; trends are subject to the source coverage
limitations above and to any data the user chooses to clear.

### Back-fill on first run

On first run after this store ships, Session Insights back-fills from the transcripts still present:
it indexes the Claude and Copilot sessions it can still read and reconciles their contributions into
the month files. Back-fill covers only the retained transcripts, so history before the CLIs'
retention window cannot be recovered and is simply absent. Back-fill uses the same identity and
reconciliation rules as subsequent indexing, so a crash can be safely re-run without duplicates.
Only successfully identified and persisted contributions survive deletion of the underlying
transcripts.

## Consequences (Results)

- No new package and no owner approval needed; the store reuses the existing JSON + `IFileSystem`
  approach. The atomic temp-and-replace write is new code here, not a reused pattern.
- Stable contribution identities preserve observed history across partial pruning and permit
  attribution corrections without double-counting, at the cost of more rows than daily rollups.
  Source identity and revision guarantees must be validated before implementation.
- Files are human-readable and diffable, easy to back up and inspect, and a corruption is contained
  to one month with malformed lines skipped.
- In-memory grouping is adequate at single-developer scale; if data volume ever outgrows this (for
  example a shared or multi-user deployment), this ADR is revisited and SQLite reconsidered.
- Keeping data forever means the store grows until the user clears it; size is activity-dependent
  and sharded by month.
- Back-fill cannot reconstruct history older than the CLIs' own retention, so the earliest trends
  begin at the oldest transcript present on first run.

## Amendment 2026-12-11: record kinds beyond metric contributions are stored as ADR-0021 decides (#248)

ADR-0021 amends this record and does not supersede it. The monthly JSON-lines files decided above stay the store for metric contributions, and ADR-0021 adds per-prompt contributions to them. User-entered, derived and machine records go in a SQLite database, which ADR-0021 decides and whose packages the owner approved for that design on 2026-12-11 (they are added only when ADR-0021 is implemented). The "Never stored" list above is updated by ADR-0021 (repository names and file or folder names only after consent). This ADR's status is unchanged.

Two changes to the files decided above, both proposed in ADR-0021 and in effect now that ADR-0021 is accepted:

- Retention. The per-prompt rows ADR-0021 adds to the month files are removed after a retention period (12 months, the owner's decision of 2026-12-11 in ADR-0021). The statement above that no time-based auto-deletion is added then holds only for the metric contribution rows, which stay until cleared.
- Settings delete. Besides the clear action above, which deletes the whole `snapshots/` directory, Settings can delete the rows of one record kind. That rewrites the month files without those rows, using the same temp-and-replace write.

The original text, status and decision above are otherwise untouched.

## Amendment 2026-12-19: the identity grain, the Clear and consent-loss rules, the names carve-out and the salt are decided, and the ADR is accepted (#544)

This amendment is part of #69 (usage snapshot store) and is the first step of it. It appends to the record above and rewrites none of it. The owner decided that it sets this ADR to Accepted, so the Status line above changes from `Proposed (2026-11-25)` to `Accepted (2026-12-19)`, and nothing else in the text above changes. Where this amendment says something different from the text above, this amendment applies, and it names the passage it changes.

The decisions marked as the owner's were made in the session on 2026-12-19 (or on the date given). They are the owner's choices on scope, not legal conclusions, and no human privacy review has taken place. The lawful basis, the consent texts and where the consent record lives are not restated here: they are in the ADR-0021 amendment of #543 (`0021-store-developer-insights-in-sqlite-next-to-the-metric-jsonl-files.md`), which this amendment links to and does not repeat.

### The spike behind the grain

The text above says to measure a representative year before implementation, and that a source adapter must establish identities that survive rereads and partial pruning. A local spike (a throwaway script run once against the running developer's own Claude Code and Copilot CLI session folders; the script and its raw output are not kept in the repository) measured identity and size. It reports aggregates only: no prompt text, tool arguments, paths, names or ids went into its output. **It was measured on one developer's machine**: 2,040 Claude transcript files (1,882 of them subagent transcripts; 491,630 rows covering 36 days, which is what Claude Code had not yet deleted) and 110 Copilot `events.jsonl` files (194,599 events on 44 distinct days that have at least one event). The figures show what is possible on one machine, not what a typical user has.

Claude Code identity:

- Distinct identifiers: 56,300 `message.id`, 73,055 `tool_use.id`, 14,610 hook-row `uuid` and 7,305 user-turn `uuid`. Distinct per day (first day seen): `message.id` median 1,480 and at most 5,346; `tool_use.id` median 1,932 and at most 6,959; hook `uuid` at most 1,150; user-turn `uuid` at most 497.
- Stability across two reads: a second read of the same folders found every identifier of the first read, none under another first day and none under another number of session ids. It also found a few new ones (6 `message.id`, 8 `tool_use.id`, 4 hook `uuid`, 1 user-turn `uuid`), all expected to come from sessions that were still being written during the spike.
- Streaming revisions: 42,755 of the 56,300 `message.id` values (76%) occur in more than one row, with a median of 2 rows and at most 36. 4,529 of them (8%) carry different token values in different rows, so a read has to choose one revision. `ClaudeSessionReader` already does: per `message.id` it keeps the whole row with the largest token total (`TokenUsage.Total`), not a per-field maximum. Their row `uuid` differs per row (42,639 `message.id` values have more than one `uuid`), so the row `uuid` is not an identity for a message; `message.id` is.
- 144 `tool_use.id` values occur in more than one row, and 144 in more than one file; this is consistent with the copies of a resumed session (below).
- One `message.id` crossed midnight (local time). That is the case "`day` is fixed at first write" below is for.
- Resume or fork: **241 `message.id` values (0.43% of all) occur under two session ids**, 253 in two or more files; the same holds for 131 `tool_use.id`, 178 hook `uuid` and 86 user-turn `uuid` values. A resumed session copies earlier rows into a new file together with their identifiers. For 240 of the 241 the token values agree; the other has more than one value, which was not investigated further.
- Partial pruning: Claude Code deletes whole files. The spike deleted nothing, so how an identifier behaves when a file is pruned between two reads was not measured. > TODO: confirm with a real pruned folder.

Copilot CLI identity:

- Every one of the 194,599 events has a top-level `id`. All are distinct, none occurs in two files, and none maps to a second event type or timestamp. A second read gave the identical set. Every one of the 21,484 `tool.execution_start` events has a `toolCallId`, and each is unique. So Copilot events carry an id that was stable across rereads on this machine.
- Not measured: an `id` across a Copilot session resume (no event id occurred in two files, so no resumed session with copied events showed up in this data; > TODO: confirm), and Copilot CLI versions other than the ones on this machine.

Size, one month, under a modelled row. The row was modelled with every field present (the five token fields, the count fields, `projectHash`, `saltId`, provenance) at 473 to 608 bytes depending on the kind, and 755 bytes for a slice row. Nothing was written to a store, so these are estimates.

| Month | Claude, one row per source event | Copilot, one row per source event | Claude, one row per (session, file, day, model) |
|---|---|---|---|
| 2026-09 | none (no retained Claude transcripts) | 5,370 rows, about 3.0 MB | none |
| 2026-10 | none (no retained Claude transcripts) | 36,255 rows, about 20.0 MB | none |
| 2026-11 | 46,129 rows, about 25.9 MB | 6,315 rows, about 3.5 MB | 806 rows, about 0.6 MB |
| 2026-12 (19 days when measured) | 105,141 rows, about 59.1 MB | 1,398 rows, about 0.8 MB | 1,368 rows, about 1.0 MB |

The heaviest month is about 59.1 MB for Claude events alone and about 59.9 MB with Copilot events (2026-12, and that month was not yet complete), against the owner's limit of 10 MB (MB here is 10^6 bytes). Copilot's heaviest month for per-event rows is about 20.0 MB (2026-10). The Copilot event rows are counted for tool starts, assistant turns, user messages and usage records only, and use the size of a tool row. The Copilot slices (from `session.usage_record` events) were 59 rows or fewer in any month.

### The grain (changes "The unit of storage is a metric contribution from a source event")

The owner's rule was: if the heaviest month is 10 MB or less, the grain stays one row per source event as decided above; otherwise it is one row per session, day and model. The heaviest month is above 10 MB, so **the grain changes, deliberately**. A row is one **slice**: one (source, session, transcript file, day, model). A session's main transcript and each subagent transcript are separate files, so they are separate slices. One row per session alone, without a day, is not used because it cannot assign a day.

- A slice is identified by `source`, `sessionId`, an opaque identifier of the transcript file within the session (never a path or a file name), `day` and `model`. The `contributionId` of a row is an opaque identifier built from those parts. > TODO: confirm the exact derivation in the implementing step; it must verify uniqueness and stability, as the Record schema above says.
- The identity of a slice does not need the source's event identifiers, and its measure fields are rebuilt from a read of the transcript file. The spike found that, across two reads, every `message.id` was still present with the same first day and the same number of session ids. It did not compare token values across reads, so exactness of a rebuilt value is not claimed here. Within one read a slice takes, per `message.id`, the revision that `ClaudeSessionReader` keeps (the whole row with the largest token total). Whether to use a per-field maximum instead is > TODO: confirm in the implementing step; the spike did not compare it.
- **Copilot** uses the same slices. Copilot events carry stable ids on this machine, so the coverage label and the "no exact deduplication" statement that the text above requires when a source has no stable id are not needed on the evidence of the spike. They stay available for a source or a version that proves not to have one. > TODO: confirm for other Copilot CLI versions and for a resumed Copilot session.
- **Resumed or forked sessions.** A resumed session is a second session id with its own transcript file and copies of earlier rows. Keyed by session id, a slice of the copy counts those rows again, as the session totals of the application do today. This is 0.43% of `message.id` values on the measured machine. > TODO: confirm with the owner that this overcount is accepted; keying such rows by identifier alone is not possible at this grain.
- **Session totals.** Cumulative values that the source reports once per session (Copilot premium requests and nano-AIU in `session.shutdown`, and its per-model totals) are one `session-total:<kind>` contribution per session. It is reconciled as a revision of the same unit, as the text above requires for cumulative source values. It is never added to the values of the slices of the same session (the per-event `session.usage_record` cost), so a value is never counted twice. A `session-total:<kind>` row is a metric contribution under the history consent; it is not one of the per-session records that the ADR-0021 amendment of #543 leaves unstored.
- **Harness fields at slice grain.** `harnessEvidence` and `harnessVersion` are defined per contribution above, but one slice can span two harness version windows, and #72 and `docs/metrics.md` group tool and hook counts by version window. How a slice carries its harness evidence and version (for example by adding the version window to the slice identity) is not decided here. > TODO: confirm

### Revisions, `day` and the month index (adds to "Overlap-aware reconciliation")

The revision rule across reads:

- Within one read, the streamed revisions of one `message.id` resolve to one revision, the one `ClaudeSessionReader` keeps today (the whole row with the largest token total). A per-field maximum is a possible change > TODO: confirm.
- A **complete read of a transcript that is present** replaces the stored values of its slices, lower values included. This is needed because a counting rule can change (ADR-0026 changes how Claude activations are counted when a session is re-indexed).
- An **incomplete read** (a transcript being written, or a partial parse) never lowers a stored value.
- A slice or a session total that is not seen in a read is not touched.
- The row's revision provenance records which kind of read wrote it.

`day` is fixed at first write. The store keeps an index from a row's contribution identifier to its month, so that a later read that computes another day for the same unit (a time zone or daylight-saving change, or a message that crosses midnight) updates the stored row in place and does not write a second copy. There are no moves across months. For a unit whose identity does not include `day`, this settles the open item above about a recovery protocol for cross-month moves. A slice is keyed by `day`, so it is not settled for slices. > TODO: confirm in the implementing step how an event that changes day is assigned when its slice is keyed by `day`.

### Clear, withdraw and consent loss (adds to "Retention policy")

This section changes two passages above. The Retention policy says Clear "deletes the `snapshots/` directory", and "Settings delete" (the amendment of #248) says the clear action "deletes the whole `snapshots/` directory". A Clear instead deletes **everything under `snapshots/` except `salt.json` and `cleared.json`**: the month rows, the month index (the index from a contribution identifier to its month, above) and the name files. It keeps the salt and the Clear watermark (the owner's decision of 2026-12-19). A Clear does not delete the salt; a withdrawal of `usage-history` deletes it, and "Delete all" in Settings still removes it (item 6 of ADR-0021). ADR-0021 item 4 puts per-prompt records in the same `snapshots/` month files, so where the delete of one consent kind stops and another begins needs the later storage design. > TODO: confirm

The Clear keeps the time of the Clear, so that cleared history does not come back from a transcript that is still on disk. It is a watermark, written as two copies, and the later of the two always wins, so losing one copy does not bring history back.

- **Two watermarks.** The time of the Clear is written to the `usage-history` entry of `consents.json` (in the data root; the field name is chosen in the implementing step, > TODO: confirm) and to `snapshots/cleared.json`, each with temp-and-replace, and it holds the time only, not a salt identifier. A Clear that is interrupted is finished at the next start, keyed on the Clear time. File times are never compared. > TODO: confirm in the implementing step, which must close two gaps without this amendment deciding the mechanism: (1) no row carries a write time (only the data time, `day` or the session start), so on the Clear's own day a leftover slice from before the Clear and a slice written after it can share one identity (and a slice that a read did not see is left untouched, as the revision rules say); (2) recovery needs both watermark copies to be durable before the first delete.
- **A withdrawal of the history consent (`usage-history`) deletes the history data**: the month rows, the month index, the name files, both copies of the Clear watermark (`snapshots/cleared.json` and the Clear time in `consents.json`) and the salt. It does not touch the data of other consent kinds, except the names of `agent-names`, which it withdraws as well. A grant of `usage-history` after its withdrawal therefore starts with both watermark copies deleted, so a surviving `snapshots/cleared.json` cannot bring an old watermark back. Withdrawing `usage-history` also withdraws `agent-names` and deletes the names, as the ADR-0021 amendment of #543 decides.
- **A grant of `usage-history` after its withdrawal** resets the Clear watermark (both copies were deleted by the withdrawal), and the back-fill reads everything still on disk. **A grant of `usage-history` after a lost or unreadable `consents.json`, with no withdrawal of `usage-history` in between, does not reset it**: the copy in `snapshots/cleared.json` stays in force, so what the user cleared stays cleared. A lost file is not a choice to bring history back. This is the owner's decision of 2026-12-19, not a legal conclusion.
- **What may be written after a Clear, per kind:**
  - Rows built from a source event (only if the grain is ever per event) are written only for events at or after the watermark.
  - Slices (Claude and Copilot): rebuilt only from the events at or after the watermark. If the events of a slice cannot be separated by time, no slice is written for a day that straddles the watermark.
  - `session-total:<kind>` rows: only for sessions that started at or after the watermark. A Copilot session that straddles a Clear never brings its earlier cumulative total back.
  - **Name rows** (below) follow the metric rows: a name row is written only where its metric row may be written under these rules. Granting `agent-names` after a Clear, or granting it again after its withdrawal, never resets the watermark, and while that Clear's watermark is in force never brings back names, session ids or days from before the Clear. (After a withdrawal of `usage-history` the watermark is reset by a later grant of `usage-history`, as above.)
- **Consent loss and a declined re-ask (a #69 design rule, not a new owner decision).** It is consistent with decisions 5 and 6 of the ADR-0021 amendment of #543, which the owner made. A missing or unreadable `consents.json` stops writing, deletes nothing and asks again. A decline in that re-ask, for each consent kind, **pauses and keeps**: writing stays paused and the stored data stays. The same holds for a declined new consent text. **Only an explicit withdrawal of a consent kind deletes** (that kind's data, as above), besides the user's own Clear. A decline never deletes. Keeping data while no consent record can be shown is an open point for the AI-assisted privacy review that #543 requires, not decided here. > TODO: confirm
- **Where the consent state lives** is decided in the ADR-0021 amendment of #543, not here. The Clear watermark above is the one item of this ADR that is written to both places.

### Names are carved out of "tool arguments" (changes "Never stored")

The "Never stored" list above names tool arguments. For Claude a skill, agent or subagent name arrives inside tool-use input, so a carve-out is needed to store a name at all.

- **Carve-out.** Four fields: `skillName`, `agentName`, `subagentName` and `pluginName`. They are read from tool-use input or event fields. `agentName` is filled only where a source gives an agent name. There is no allowlist. Nothing else from tool arguments, tool output or a prompt is stored, and a name is never taken from a prompt.
- **A separate consent.** A name is stored only under the separate consent `agent-names` defined in the ADR-0021 amendment of #543, and never without it. Without it only the counts are stored. Withdrawing `agent-names` deletes only the names; withdrawing `usage-history` withdraws it as well.
- **Apart from the metric rows.** Names are in side files `snapshots/names/YYYY-MM.jsonl`, keyed by source, session id and contribution identifier, so that withdrawing `agent-names` deletes one folder and does not rewrite every month file. A name never goes on a metric row. Names are back-filled from transcripts that still exist. The retention of the name files follows the metric rows (kept until cleared, or until `agent-names` or `usage-history` is withdrawn). > TODO: confirm
- Everything else on the "Never stored" list stays as it is, together with the changes ADR-0021 made to it.

### The project hash salt (decides the open question of "Project hash salt")

The salt behind `projectHash` is **not recoverable** (the owner's decision). It is a random value with a random `saltId`, kept for now in `snapshots/salt.json`, outside the month files. A Clear does not delete it; a withdrawal of `usage-history` deletes it, and "Delete all" in Settings still removes it (item 6 of ADR-0021; see "Clear, withdraw and consent loss"). A new salt means a new project identity, and every row carries the `saltId` that produced its `projectHash`, so the break shows in a project's history as a labelled break and not as silent mis-counting. A new salt and `saltId` are created at the first grant of `usage-history` and at a grant of `usage-history` after its withdrawal (a withdrawal of `usage-history` deletes the data and the salt). None is created after a lost or unreadable `consents.json`, nor after a Clear alone (the owner's decision of 2026-12-19, not a legal conclusion), because after a lost file the data is kept and a new salt would split every project's history. What happens when `salt.json` itself is lost or unreadable, while the history data is kept, is not decided: > TODO: confirm. Where the salt lives (the working location is `snapshots/salt.json`, while `docs/metrics.md` says next to `snapshots/`) is > TODO: confirm.

### Fields added to the record schema

From the Schema check of `docs/metrics.md`: `permissionDenials`, `userTurns`, `assistantTurns`, `subagentAssistantTurns` and `saltId`. A value that a source cannot give (for example subagent turns from a backend that did not count them) is stored as not available, never as 0. The name fields above are separate, on the name rows.

`agentInvocations` is **not written** (the owner's decision). `subagentInvocations` and `skillInvocations` stay. The application counts subagents and skills only and has no separate figure for an agent. Where a source gives an agent name, it goes on a name row as `agentName`.

### Delivered work is retired (supersedes the "Delivered work" section)

Delivered work (story points, sprints, team data, Azure DevOps, git or pull request counts) is out of scope (owner decision of 2026-12-18; #75 and #81 were closed as not planned). No delivered-work store is built and no cost is joined to delivered work. The "Delivered work" section above no longer describes a plan. Tokens are the primary efficiency measure, and money is at most a labelled estimate (#76).

### A stale statement

The text above says `invocation` is the only harness-evidence kind Copilot produces. That is stale: ADR-0026 records that Copilot already yields an `activation`, from a `sessionStart` `hook.end` whose output carries the version line, and `invocation` from a `skill.invoked` event for the harness plugin. The `harnessEvidence` field is unchanged.

### Consequences of this amendment

- The store is about 60 times smaller than per-event rows on the measured data (about 1.0 MB against about 59 MB in the heaviest month), at the price of slices that are replaced by a complete read, not added to. A transcript that is read incompletely, or pruned, keeps the last values stored. Owner: whoever implements the store (#69). Trigger: the store step.
- The grain is a measurement on one machine. Revisit it if a month on another machine is much heavier per slice than here, or if a later metric needs a per-event row (a later grain change needs its own decision, because a Clear and a back-fill would destroy months whose transcripts are pruned). Owner: the repository owner.
- Names add the `agent-names` consent and a second set of files to delete and to export. Owner: #69 and the ADR-0021 amendment of #543.
- When this amendment merges, `docs/metrics.md` is stale in these places, among others: the `agentInvocations` mentions (the subagent, agent and skill usage metric and the Schema check table); the statement that ADR-0008 is still `Proposed`; the Schema check table that marks `permissionDenials`, `userTurns`, `assistantTurns`, `subagentAssistantTurns` and `saltId` as "missing; add before the store ships"; the name-fields note ("do not exist yet", "must therefore carve names out", the delete mechanism "left to the ADR-0008 amendment of #69"); the statement in the scope rules that the ADR-0008 amendment of #69 is still to be done; the salt "deleted with the data" in the per-project caveat and in the salt note of the Schema check (a Clear now keeps it); the salt "kept next to `snapshots/`" (its working location here is `snapshots/salt.json`, to be confirmed); and the salt described as not yet in ADR-0008. Update it in a follow-up; this change does not edit it. Owner: the repository owner. Trigger: the merge of this amendment.
- The open points marked `> TODO: confirm` above are for the owner, or for the implementing step named in each.

## Amendment 2026-12-20: harness fields at slice grain, the modelless slice, name rows, identity, day changes, Clear and salt mechanics (#562)

This amendment is part of #69. It appends to the record above and rewrites none of it. It settles items that the amendment of #544 left to the implementing step, and records the owner's decisions of 2026-12-19 on the harness fields, the modelless slice and the name rows, and of 2026-12-20 on the strict reading of the harness rule, the retention of the name files, a changed day, resumed or forked sessions, a new text after a Clear, the withdrawal, a lost salt and "Delete all". Where it changes a passage of an earlier part of this record, it names the passage. The decisions marked as the owner's are choices on scope, not legal conclusions; no human privacy review has taken place.

### Harness fields at slice grain (decides "Harness fields at slice grain"; the owner's decision of 2026-12-19)

- For the first release, `harnessVersion` is stored when every event counted on the slice has the same attributed version, and is null otherwise. Null means "unknown". The attributed version of an event is the version window of the application's harness attribution (ADR-0026) that holds it; an event outside every window is unattributed, and a slice with an unattributed event has a null `harnessVersion`. This strict reading is the owner's decision of 2026-12-20.
- `harnessEvidence` is the strongest evidence seen in the slice: `activation`, then `invocation`, then `none`.
- The slice identity does not change.
- A view per harness version counts a slice with a null `harnessVersion` as unknown. `docs/metrics.md` says so.
- Later, the harness version becomes part of the slice identity, with a replacement rule for a version that changes for stored events. That change, its rule and its timing are tracked in #563 and need their own amendment.

### The modelless slice (adds to "The grain"; the owner's decision of 2026-12-19)

A counter is stored on the slice of the model of the event it is counted from. An event that names no model (a user turn, a hook run, a permission denial; for Copilot every event except `session.usage_record`) adds its count to the modelless slice of the same source, session, transcript file and day, whose `model` is null. No count is attributed to a model that its event does not name. A Claude subagent transcript with no matching `Agent` or `Task` call, which the application counts as an `unknown` subagent, is counted on the modelless slice of the session's main transcript, on the local day of that subagent transcript's first timestamped row, or on the main transcript's first day when it has none.

### Name rows (changes the "Carve-out" bullet and "Apart from the metric rows" in "Names are carved out", and the last sentence of "Fields added to the record schema"; the owner's decision of 2026-12-19)

- The four name fields of the "Carve-out" bullet become one `kind` and one `name`: a name row is one row per (`contributionId` of the slice, kind, name) with a `count`, where the kind is `skill`, `agent`, `subagent` or `plugin`. A name row holds no other field: no argument, path, session id, project, day or model.
- "Where a source gives an agent name, it goes on a name row as `agentName`" now reads: it goes on a name row of kind `agent`.
- Per slice, the counts of kind `skill` add up to the slice's `skillInvocations`, and those of kind `subagent` to its `subagentInvocations`. An invocation without a name is counted under the name `unknown`.
- Sources: Claude `Agent` and `Task` tool input `subagent_type` (kind `subagent`) and `Skill` tool input `skill` (kind `skill`; kind `plugin` only where a plugin name is shown to be part of that input); Copilot `subagent.started` `agentName` (kind `subagent`, because the application counts that event as a subagent), `skill.invoked` and `skill.invoked_ref` `name` (kind `skill`) and `pluginName` (kind `plugin`). Kind `agent` is written only when a source gives the name of an agent that is not a subagent; no source does today.
- A Clear and a withdrawal delete name rows through the shared slice id, together with the name files. The name files are kept as long as their metric rows: until a Clear, or a withdrawal of `agent-names` or `usage-history`, with no time-based removal (the owner's decision of 2026-12-20).

### Identity of a row (settles the `contributionId` derivation of "The grain")

- `contributionId` is the lowercase hexadecimal SHA-256 of the UTF-8 text `v1|<source>|<sessionId>|<fileKey>|<day>|<model, or empty for the modelless slice>`, and for a session total `v1|<source>|<sessionId>|session-total:<kind>`.
- The session-total kinds are `premium-requests`, `nano-aiu`, and `model:<model>` for a per-model total (one row per model, holding its request count and token fields), so per-model totals of one session never share an identifier.
- `fileKey` is `main` for the session's main transcript, and for any other transcript file the lowercase hexadecimal SHA-256 of its file name relative to the session's folder. It is never stored on its own, and no path or file name is stored.

### `day`, a changed day and the month index (settles the TODO of "Revisions, `day` and the month index" for slices)

- `day` is the local date of the event's instant under the machine's time-zone rules. For a Claude `message.id` with several rows, it is the time of its first row in the read. A `session-total` row takes the day of the session start, fixed at its first write through the month index.
- The month index maps each `contributionId` to its month and to a file group key (the SHA-256 of `<source>|<sessionId>|<fileKey>`).
- **This changes four passages (the owner's decision of 2026-12-20):** "cross-month moves need an atomic recovery protocol before they are supported" (Record schema), "Leave unseen contributions untouched" (Overlap-aware reconciliation) and, in the amendment of #544, "A slice or a session total that is not seen in a read is not touched" and "There are no moves across months". When a complete read of a transcript file that is present produces a different set of slices than the store holds for that file (for example after a change of the machine's time-zone setting), the stored slices of that file that the read did not produce are replaced. Within one month file, one atomic rewrite does it. Across month files, this is the recovery protocol: a marker `snapshots/replace-pending.json` lists the stale `contributionId`s with the phase `writing`; the new slices are written; the phase becomes `deleting`; the stale slices are deleted; the marker is deleted. At start, a marker in phase `deleting` is finished, and a marker in phase `writing` is dropped with the stale slices kept. A crash during this protocol causes at worst a double count until the next complete read, never a loss. An incomplete read never deletes or lowers anything, and a slice of a file that is not present is never touched. A present file that is read completely may lower stored values, as the amendment of #544 already allows, and a complete read removes the slices of rows that a present file no longer holds; if a present file can lose rows (partial pruning), that removes counted history, which is the risk of the pruning question. Partial pruning was not measured and stays > TODO: confirm.
- The kind of read is stored on each row as `readKind`: `complete`, or `incomplete` when a malformed line was skipped or the file was written within the application's active-session window. The per-field maximum is not adopted; the whole row with the largest token total is kept.

### Resumed or forked sessions (decides the TODO of "Resumed or forked sessions"; the owner's decision of 2026-12-20)

The overcount is accepted: a resumed or forked session counts the rows it copies again under its new session id, because de-duplication across session ids is not possible at slice grain. `docs/metrics.md` says so.

### Session totals and the history consent (adds to "Session totals")

A `session-total:<kind>` row is a metric contribution covered by the `usage-history` consent of the ADR-0021 amendment of #543, and not one of the per-session records of item 4 of ADR-0021.

### The Clear (settles the two gaps of "Two watermarks")

Inside the store lock, in this order: (1) a marker `snapshots.clear-pending` is written beside the `snapshots/` folder, holding the Clear time; (2) the Clear time is written to the `clearedAt` field of the `usage-history` entry of `consents.json`; (3) the Clear time is written to `snapshots/cleared.json`; both with temp, flush to disk and replace; (4) the month rows, the month index, the name files and any `replace-pending.json` are deleted; (5) the marker is deleted. At start, before anything is written, a marker that is still present repeats (2) to (5) with its Clear time; a copy that already holds a later time keeps it. No slice from before the Clear survives, and both watermark copies are durable before the first delete. After a Clear every event before the watermark is dropped when slices are built; an event without a time on the watermark's day is dropped. A give of a new `usage-history` text never moves or resets the watermark, so nothing from before a Clear comes back (the owner's decision of 2026-12-20).

### The withdrawal of `usage-history` (adds to "Clear, withdraw and consent loss")

In this order: (1) the withdrawal is recorded in `consents.json` (for `agent-names` too when it was given) and the Clear time is removed, in one durable write; (2) the `snapshots/` folder with everything in it, the marker `snapshots.clear-pending`, the lock file `snapshots.lock` and every copy of an unreadable consent record that was renamed aside (`consents.unreadable-<time>.json`) are deleted. At start, a recorded withdrawal whose data still exists repeats (2). In #69 the application never deletes `consents.json`. The uninstaller removes the default data folder, and with it `consents.json` and the copies renamed aside; a data root that the user configured (ADR-0021, decision 9) is not removed by the uninstaller, so `consents.json` and those copies stay there until the user deletes them. > TODO: confirm (the configured-root case). A renamed-aside copy is kept until such a withdrawal, or until the user deletes it by hand; it is listed and exported, and has no delete action of its own (the owner's decision of 2026-12-20).

### The salt (adds to "The project hash salt")

The salt stays in `snapshots/salt.json`. A **first grant** of `usage-history` is a grant when the consent record has no `give` or `withdraw` answer for it (a `decline` does not count) and there is no salt file, no month file, no month index, no `cleared.json` and no renamed-aside consent file. A grant with no `give` or `withdraw` answer on record where any of those exist is a grant after a lost record: no new salt, and the Clear watermark of `cleared.json` stays. The store creates a salt by itself only at a first grant and at a grant after a withdrawal of `usage-history`; a new salt also comes from the user's explicit action to start a new project key, described below. When `salt.json` is missing or unreadable while `usage-history` is given, at any time other than the grant that creates it, writing of `usage-history` pauses and nothing is deleted. The user can then start a new project key: a new salt with a new `saltId`, after which a per-project series shows a labelled break; Clear and withdrawal stay available (the owner's decision of 2026-12-20).

### A later "Delete all"

#69 builds no separate "Delete all"; there, withdrawing `usage-history` deletes all of its data. A later issue builds "Delete all" (item 6 of ADR-0021) when more consent kinds exist, and its own design decides how it treats the Clear watermark and `consents.json` (the owner's decision of 2026-12-20). It removes the salt, as item 6 of ADR-0021 and the amendment of #544 already say.

### Consequences of this amendment

- A harness version view shows slices that span two versions, or hold unattributed events, as unknown until #563 changes the identity. Owner: the repository owner. Trigger: #563.
- A complete read may replace slices across months through the marker protocol; a crash causes at most a temporary double count. Owner: whoever implements #546. Trigger: the store step.
- `docs/metrics.md` is updated to this amendment in the first-release pull request of #69 (#555). Owner: whoever implements #555. Trigger: that pull request.

## Amendment 2026-12-20: no message is counted twice across the files of a session (#580)

This amendment is part of #69. It appends to the record above and rewrites none of it. It records the owner's decisions of 2026-12-20:
- a `message.id` is never counted twice in the stored rows within one session;
- a copy made under a new session id (resume or fork) stays the known limit of the amendment of #562;
- a session that loses a transcript file is held for good;
- a switch to another project folder is written only as a continuation;
- the user sees one count of held sessions and a neutral line when a store file cannot be read.

Where it changes a passage of an earlier part of this record, it names the passage.

### Why

A slice holds the counts of one transcript file, and a slice of a file that is not read is not touched. A message, a tool use or a tool result that occurs in two files of one session is counted once, on one of them. If that file is later pruned, the next complete read counts the item on the other file, while the slice of the pruned file still holds it. The store holds no event identifiers ("The grain", amendment of #544), so it cannot subtract the item. Two further cases count twice as well: an item that moves out of a file that is read incompletely, which can never lower its slice, and a write that is interrupted between two month files.

### Attribution within one read

- A transcript's files are read in one order: the main transcript first, then the other files by ordinal order of their names. The application's session figures use the same order.
- Each counter is counted once, on the slice that the application's session figures take it from:
  - tokens and turns: the file of the kept revision of the message (the largest token total; a tie goes to the later file);
  - tool calls and tool failures: the file and the day of the first tool result for the tool use, on the model of the assistant message that holds the tool use, or on the modelless slice when that use was not seen earlier in the read;
  - invocations and their names: the file and the day of the first tool use;
  - user turns, hooks, hook failures and permission denials: their row. The double count of a denial row that is in two files is fixed in #579.
- The counted rows of a message are the rows with its `message.id` that the application's session figures count: a model other than `<synthetic>`, not an API error message, with token usage, and not in a report turn. The day of a message is the local date of the earliest instant among its counted rows in the read. This changes "For a Claude `message.id` with several rows, it is the time of its first row in the read" (`day`, amendment of #562).
- For its day only, a row without a time takes the time of the row before it in its file. With none before it, it takes the first timestamped row of its file, then of the main transcript. A session with no timestamped row writes nothing. A time taken this way places a row on a day; it never shows that the row came after a Clear (below).
- Subagent transcripts with no matching `Agent` or `Task` call are counted by number on the modelless slice of the main transcript, on the main transcript's first day: the day of the earliest time recorded in the main transcript, or, when it records none, of the earliest time recorded in the session. This changes "on the local day of that subagent transcript's first timestamped row" (amendment of #562).
- The file key of a transcript file other than the main one is the lowercase hexadecimal SHA-256 of the UTF-8 text of its name relative to the session's folder. Before hashing, the name is written with `/` as separator and lowercased (invariant). This changes the `fileKey` bullet of "Identity of a row" (amendment of #562), which hashes the name as it is given. Nothing has been written in production yet, so no stored key changes. A later change of the key needs a new key version and a migration of the month index.

### After a Clear

- Rows are de-duplicated first, then filtered: the watermark is applied to counted units, never to rows before de-duplication. The units and their rows are:
  - a message: its counted rows;
  - a tool call: every tool result row for its tool use;
  - an invocation: every row with its tool use;
  - a user turn, hook or permission denial: its own row;
  - for Copilot CLI, every event is its own unit.
- A unit is kept only when every one of its rows records its own time, and the earliest of those times is at or after the watermark. A unit with a row that records no time is dropped, whatever time that row takes for its day.
- The count of subagent transcripts without a matching call cannot be split by file, because the application cannot tell which file is unmatched. It is kept only when the session started at or after the watermark, where the session start is the earliest time recorded in the main transcript; when the main transcript records no time, the count is dropped. Its name rows follow it. This rests on an assumption that was not measured: the subagent transcripts of a session are written only after its main transcript starts, so a session that started after the Clear holds no subagent work from before it. > TODO: confirm with real session folders that hold a subagent transcript without a matching call. Owner: the repository owner. Trigger: the implementing step of #551. This is the same test as for `session-total` rows.
- So after a Clear nothing is written unless each of its rows records a time at or after the watermark. The one exception is the count of unmatched subagents, which is written only for a session that started at or after the watermark, under that assumption. Nothing is kept that the earlier rules dropped.
- This changes two passages:
  - "After a Clear every event before the watermark is dropped when slices are built; an event without a time on the watermark's day is dropped" ("The Clear", amendment of #562). The watermark now applies per unit, and a unit with a row that records no time is dropped on every day.
  - "Slices (Claude and Copilot): rebuilt only from the events at or after the watermark. If the events of a slice cannot be separated by time, no slice is written for a day that straddles the watermark" ("What may be written after a Clear, per kind", amendment of #544). A slice is now rebuilt from the units kept under this rule, so no slice holds anything from before the watermark.
- The rules for `session-total` rows and name rows in that passage are unchanged.

### What the store is told, and what it keeps

- A read reports every file it read, with the read kind of the session, also a file that produced no slice. For Copilot CLI that is `events.jsonl` only; `workspace.yaml` counts nothing and is not listed.
- Every slice carries its file key in memory; a slice without one is refused.
- The month index keeps:
  - for each slice, its month, its file group key and a session key (the SHA-256 of `<source>|<sessionId>`);
  - for each session, the file group keys of every file read at its last write.

  This extends the month-index definition of the amendment of #562.
- `session-total` rows have no file group key. They are outside the per-file replacement, and are reconciled only as revisions of the same unit.
- A row of a session or file that the batch does not list is not touched.
- While `agent-names` is not given, a write leaves every stored name row as it is, and no comparison below looks at name counts.

### When a session is held

A held session gets nothing written, and its stored rows are kept as they are. A session is held in these cases. A held session has one reason: the first case that applies, in this order:
1. **Held for good:** when the index keeps a file of the session that the read did not list, for example a pruned transcript file. This is the owner's decision of 2026-12-20. It applies the fallback of the text above ("leave previously stored values intact") to pruning within a session.
2. **Held until a complete read:** when the read is incomplete and would do any of these:
   - drop a stored slice;
   - lower any measure field of a stored slice (a stored value against a value that the read cannot give counts as lower);
   - while `agent-names` is given, lower or drop a stored name count.

   This sharpens "An incomplete read (a transcript being written, or a partial parse) never lowers a stored value" (amendment of #544).
3. **Held until it is a continuation:** when the session id exists in more than one project folder. The read is then written only if it reproduces or exceeds every stored slice of the session, and, while `agent-names` is given, every stored name count. This is the owner's decision of 2026-12-20 on a switch of project folder.
4. **Held while names cannot be rewritten:** when a slice with stored name rows would be removed as stale while `agent-names` is not given. A decline never deletes (amendment of #543 to ADR-0021).

While `agent-names` is not given, cases 2 and 3 compare the metric fields only, so a declined or paused names consent never holds a session by itself.

So:
- "A complete read of a transcript that is present replaces the stored values of its slices" (amendment of #544) applies only to a session that is not held.
- "A complete read removes the slices of rows that a present file no longer holds" (amendment of #562) applies only to a session that is not held.
- "Insert newly observed contributions once" (Overlap-aware reconciliation) holds per session that is written.
- "A transcript that is read incompletely, or pruned, keeps the last values stored" (Consequences of the amendment of #544) now applies to the whole session of a pruned file.
- The invariant that the name counts of a slice add up to its invocations holds for slices written while `agent-names` was given.

### Durable writes, pauses and the start order

- Every write of the store does these, in this order:
  1. writes the month index with the old and the new entries;
  2. writes a journal `snapshots/write-pending.json`, through a temporary file, flush and replace, with:
     - the after-image of every row it writes;
     - while `agent-names` is given, the full name-row set of each slice it touches;
     - every row it deletes;
  3. writes the month and name files;
  4. writes the month index without the deleted entries and with the session's new file list;
  5. deletes the journal.

  While `agent-names` is not given, the journal has no name part, and a journal without a name part never deletes a name row.

  This replaces the protocol of `replace-pending.json` in the amendment of #562, including "a marker in phase `writing` is dropped with the stale slices kept", "A crash during this protocol causes at worst a double count until the next complete read" and the Consequences bullet "a crash causes at most a temporary double count".
- The store is paused, and writes and deletes nothing, while any of these holds:
  - `salt.json` is missing or unreadable while `usage-history` is given, at any time other than the grant that creates it (the salt passage of the amendment of #562);
  - a month file exists and the month index is missing or cannot be read;
  - a journal is present and cannot be read;
  - a new text of `usage-history` is pending or was declined (decision 6 of the ADR-0021 amendment of #543).

  For the month index and the journal, the Settings card says, in a neutral line, that the history cannot be updated because one of its files cannot be read and that nothing was deleted. No trend figures are shown. The storage summary, the export, Clear and withdraw stay available. This is the owner's decision of 2026-12-20.
- Recovery is two steps: a present journal is completed from its after-images, with its name parts applied only while `agent-names` is given; then every index entry that has no row in the month files is removed, because it is not a stored slice. Recovery runs inside the store lock, and only while `usage-history` is given and the store is not paused.
- At start, inside the store lock, before anything else is read or written:
  1. the consent state is read;
  2. a recorded withdrawal of `usage-history` is finished, which deletes the journal with the folder; a journal is never completed after a withdrawal;
  3. a pending Clear is finished, which deletes the journal;
  4. and 5. recovery, under its conditions above.

  Nothing else is deleted at start. In every other state the journal and the index entries are kept.
- When the store becomes writable later (`usage-history` is given, or a pause ends), recovery runs before its first write.
- A present journal blocks every write until it is completed.
- Readers of the store lay a present journal that can be read over the month files in memory, so no state shows a partial write, also during a pause.
- The journal is part of the delete sets:
  - a withdrawal of `agent-names` removes its name parts;
  - a Clear and a withdrawal of `usage-history` delete it.

### What the user sees about held sessions (the owner's decision of 2026-12-20)

- One count of held sessions, in the storage summary of the Settings card and in the trends response.
- Only the latest store result of a session since the application started decides whether it is in the count:
  - a hold under case 1 or case 3 puts it in the count;
  - a write, or a hold under case 2 or case 4, takes it out;
  - an exclusion of the session, or no longer finding it, takes it out too.
- The writer's first pass after start reads every session, so the count is complete from the end of that pass. Before that it is absent.
- It is shown only when it is above zero, and it is kept in memory, never stored.
- It is neutral text in the sense of "Honest metrics": no per-session list, no error styling, no button.
- The paused state is not counted.

### ADR-0021

This amendment needs no amendment of ADR-0021. Its amendment of #543 already decides that writing happens only while a consent is given, that a decline never deletes, and that withdrawing `agent-names` deletes the names. These all follow those decisions:
- the journal's roll-forward and its name parts;
- recovery and the pauses;
- the comparisons while names are not given.

### Consequences of this amendment

- No message, tool call or tool result is counted twice within one session. A resumed or forked session under a new session id still counts its copied rows again (the amendment of #562).
- After a Clear, the following are dropped. Under that assumption, nothing from before the Clear is kept.
  - a message that was in progress at the moment of the Clear, as a whole;
  - a unit with a row that records no time;
  - the count of unmatched subagents of a session that started before the Clear.
- A session that loses a transcript file is no longer updated. Claude Code deletes whole files, and a resumed session gets a new session id, so this is not expected. Partial pruning within a session was not measured. > TODO: confirm with a real pruned folder. Owner: the repository owner. Trigger: a user report of a held count above zero.
- A session found in more than one project folder is written only when a read reproduces or exceeds what is stored (case 3). Until then its figures stay as stored and it is in the held count.
- `docs/metrics.md` states the held count, the known limit and what a Clear drops in the first release (#555).

## Amendment 2026-12-22: a pending Clear pauses the store, an excluded session loses its name rows, and a Clear needs no usable consent record (#639)

This amendment is part of #69. It records what the pull request of #552 (the flows that fill and empty the history) builds beyond the accepted text. It appends to the record above and rewrites none of it. Where it changes a passage of an earlier part, it names the passage. The decisions marked as the owner's were made in the session on 2026-12-22. They are the owner's choices on scope, not legal conclusions.

### The pending-Clear marker pauses the store

"The Clear" (amendment of #544, with the order of the amendment of #562) already writes the marker `snapshots.clear-pending` first and deletes it last. This amendment decides what the marker does while it exists.

- While `snapshots.clear-pending` exists, the store is paused for three actions. Each is refused, writes and deletes nothing, and gives the same result, `ClearPending`, which is distinct from the other pause results:
  - a write of a batch;
  - recovery (completing a journal);
  - the removal of excluded sessions (below).
- A delete is never paused by the marker: a withdrawal of `usage-history`, a withdrawal of `agent-names`, the Clear itself and its repeat.
- The reason is that a Clear that fails part-way while the application keeps running must not have new rows written next to old ones, and a journal must not be rolled forward over rows that the Clear deletes. The pause ends when the Clear is finished, by a retried Clear or at the next start.
- The owner decided on 2026-12-22 that while `snapshots.clear-pending` exists, no screen shows figures or names from the usage history, because the rows from before the Clear are not yet deleted. The readers do not do this yet: after a Clear that returned `Failed` at runtime, they still show the old rows until a retry or the next start finishes the Clear. The requirement is carried by #554 (an owner note on #554 holds it). This amendment records the decision and adds no reader behaviour.
- The alternative rejected for the pause is to let the writer finish the Clear itself. Deletes belong to the user's action and to start-up, and the writer must never delete, so the writer is refused instead.
- This adds a fifth item to the list "The store is paused, and writes and deletes nothing, while any of these holds" (amendment of #580). It also qualifies "Recovery runs ... only while `usage-history` is given and the store is not paused" there: a pending Clear is a pause.
- A batch built at or before the Clear instant is refused too (`builtAt` at or before `clearedAt`): an equal instant cannot tell a batch parsed before the Clear from one parsed after it. The earlier text has no passage on this comparison, so nothing is changed there.

### Start-up step (3) finishes a pending Clear

This is step (3) of "At start" (amendment of #580), now stated for every state:

- Between the finishing of a recorded withdrawal and recovery, a pending Clear is finished in every consent state except a recorded withdrawal of `usage-history` (which deletes the marker with the folder).
- It repeats steps (2) to (5) of "The Clear" with the marker's time.
- A marker that cannot be read is finished with the application's start time. This is the owner's decision: delete too much rather than too little. Usage written between the Clear and the restart is lost.
- A Clear that cannot make a copy of its watermark durable anywhere (no `snapshots/` folder, and the consent record missing, unreadable or not writable) reports `Failed` and keeps its marker, so a retry or the next start repeats it. Start-up goes on in that case.
- The temporary file of the marker is removed by the Clear, by the start-up repeat and by a withdrawal, as the marker is.

### A Clear with a missing or unusable `consents.json`

This is the owner's decision. It qualifies step (2) of "The Clear" ("the Clear time is written to the `clearedAt` field ... of `consents.json`"):

- A Clear while `consents.json` is missing or unreadable writes the watermark to `snapshots/cleared.json` only.
- It creates no consent record and renames nothing aside. The rule of "Consent loss and a declined re-ask" (amendment of #544), that a missing or unreadable record stops writing and asks again, is not changed.

### The exclusion removal deletes name rows

When the application's own filter excludes a session, the store removes its rows, session totals, index entries and file list in one journalled write. This also holds for a session that is held: a hold protects a stored session from a read, never from its exclusion.

- The journal part of this write holds the month, the row and slice ids, and the hashed session keys that are already in the month index. It holds no name text.
- The roll-forward deletes the name rows of the purged slices while `agent-names` is not given too, so that an excluded session disappears completely. A name row is personal data of the session's work, and keeping it after the session was excluded would keep what the filter was meant to remove.
- This goes beyond three sentences of the amendment of #580, which it qualifies for this journal only:
  - "While `agent-names` is not given, a write leaves every stored name row as it is, and no comparison below looks at name counts."
  - "While `agent-names` is not given, the journal has no name part, and a journal without a name part never deletes a name row."
  - "a present journal is completed from its after-images, with its name parts applied only while `agent-names` is given".
- Removal on exclusion is a third trigger that deletes data, besides the withdrawal and the Clear. A normal write, and a journal without this purge part, keep the three sentences as they are.
- Two alternatives were rejected for the name deletion:
  - non-journalled deletes in a safe order, because a reader can see a half-removed session between two deletes;
  - leaving the name rows while `agent-names` is not given, because they would be orphan names of a session that the user does not want counted.

### Consequences of this amendment

- A Clear that fails part-way pauses the history until it is retried or the application restarts, so no row is written beside rows that the Clear will delete.
- An unreadable marker costs the usage written between the Clear and the restart. That is accepted.
- An excluded session leaves no name row behind, whatever the state of `agent-names`.
- The code that does this is in the pull request of #552.

## Amendment 2026-12-23: a Clear and a withdrawal delete only the files the app wrote, and a write never replaces somebody else's file (#695)

The data root can be a configured folder that already holds a `snapshots/` folder with the user's own files, and the text above has a Clear and a withdrawal delete them with the rest. This amendment appends to the record above and rewrites none of it. Where it changes a passage of an earlier part, it names the passage. The decisions marked as the owner's are recorded in #695, dated 2026-12-23. They are the owner's choices on scope, not legal conclusions.

### Which files are the app's own

- A file is the app's own when its whole name is on the app's list, ignoring case, each also with `.tmp`: in `snapshots/` `salt.json`, `cleared.json`, `index.json`, `write-pending.json`, `replace-pending.json` (written by the first version of the store) and `YYYY-MM.jsonl`; in `snapshots/names/` `YYYY-MM.jsonl`.
- The one exception is a file with such a name whose content proves that it is somebody else's: it can be read to the end, is complete and valid JSON, is not empty and has none of the fields that the app writes under that name.
- A damaged, cut-off, empty or unreadable file with such a name counts as the app's own and is deleted (the owner's decision).
- A store file with a new name must be added to the list.

### What a Clear and a withdrawal delete

- A Clear, a withdrawal of either consent, the repeat of a withdrawal at start and the cleanup of temporary files delete only files of the app's own. Every other file and folder stays (the owner's decision). The alternative, refusing to use a folder that holds other files, was rejected.
- Deletes go file by file. A folder goes only when nothing is left in it. A withdrawal goes on after a file that cannot be deleted and then fails, so that it is repeated; a Clear stops at the first failure.
- When `snapshots/` or `names/` is a link, the app's own files behind it are deleted too. The link stays when other files are left, and a link whose target is gone makes the withdrawal fail.
- No notice is shown about files that stayed or were renamed: a log line with a count and without names is enough (the owner's decision).

### A file of somebody else's under one of the app's names

- A write never replaces or deletes it (the owner's decision). When the app needs the name, it first renames the other file in the same folder and leaves its content unchanged, for example `index.not-from-session-insights.json`. The same holds for a folder on one of the file names, and for a file called `names`.
- For the store such a file is not there. It does not pause writing, it does not block a new salt at a grant, and it does not count as stored data for the consent text (the owner's decision).
- Checks that open no file go by name only: whether a history folder exists for the Clear and for start, whether stored data is held when the consent record is missing (the `record-missing` state), the size of the history, `namesHeld`, whether `GET /api/v1/usage-history` finds a key file, and the set of temporary files, month index, Clear time file and `replace-pending.json` in the export. So a `salt.json` of somebody else's is reported there as `unreadable`, with the new project key unavailable, although the route of that action treats it as missing; this is left to #651.

### Passages this changes

- "Retention policy": Clear "deletes the `snapshots/` directory".
- The amendment of #248: the clear action "deletes the whole `snapshots/` directory".
- The amendment of #544: a Clear deletes "everything under `snapshots/` except `salt.json` and `cleared.json`", and withdrawing `agent-names` "deletes one folder". Both delete only the app's own files, and the `names/` folder goes when nothing is left in it.
- The amendment of #562: a withdrawal deletes "the `snapshots/` folder with everything in it"; it deletes the app's own files, and the folder when nothing is left in it. In the first-grant sentence, "there is no salt file, no month file, no month index, no `cleared.json`" counts only files of the app's own. The pause while `salt.json` "is missing or unreadable" treats a file of somebody else's as missing.
- The amendment of #580: in the list "The store is paused, and writes and deletes nothing, while any of these holds", a month file, month index, journal or salt is one of the app's own. A file of somebody else's is neither a month file nor an index or journal that cannot be read. "which deletes the journal with the folder" holds for the app's journal.
- The amendment of #639: "which deletes the marker with the folder" no longer implies that the folder goes.

### Consequences of this amendment

- A user's file in the history folder is kept, under its own name or under the new one.
- A user's file that has exactly one of the app's names and is damaged, empty or has one of the app's field names is treated as the app's own: it can be overwritten or deleted, and at a first grant it can block a new salt.
- A copy under another name, such as a conflict copy of a sync client, is not deleted by a withdrawal, because the app did not write it.
- When another program replaces the app's month index while month files of the app exist, writing pauses as for a missing index, and that file stays as it is.
- After a withdrawal that left other files, `snapshots/` stays, with the access rule for the current user that was set at the grant.
- The code that does this is in the pull request of #695.

## Amendment 2026-12-23: start finishes a recorded withdrawal of agent-names (#608)

A withdrawal of `agent-names` records the answer first and deletes after it. When the delete fails or the app stops in between, the answer stays and the names stay with it. The text above finishes such a withdrawal at the next give of `agent-names` and at the next withdrawal, but not at start, where it says that nothing else is deleted. The names then stay on disk until the user acts again. This amendment appends to the record above and rewrites none of it. The decisions marked as the owner's are the owner's choices on scope, not legal conclusions.

### What start does

- A new step (3b) comes after step (3), the finish of a pending Clear, and before the recovery steps (4) and (5). It runs in every consent state that reaches step (3), that is in every state but a recorded withdrawal of `usage-history`, which deletes the names with the rest in step (2).
- It runs when the latest answer of `agent-names` that is not a decline is a withdraw (the owner's decision). A decline after a withdraw does not undo it.
- It deletes the app's own files of the `names/` folder and removes the name parts of a readable journal, as a withdrawal does. It deletes nothing when no names are held.
- A journal that cannot be read is deleted only when it was last written at or before that withdraw answer, compared to the millisecond, as at a give of `agent-names`. One written later holds metric data of the new period and is kept; it pauses the store as before.
- It takes no new lock and writes no consent record, so a start with nothing to finish creates no file.

### When the delete fails

- A names delete that fails at start with an I/O or access error is logged by the type of the exception only, without a path, and start goes on to the recovery steps (the owner's decision). The next start tries again, and so does the next give or withdrawal.
- Every other failure of start stops it as before, and the writer then runs no pass until the next start.
- This is safe for privacy: no name is written, and none is rolled forward from a journal, while `agent-names` is not given, so the names that stay are the old ones and no new ones follow.

### Options considered

- Leave it to the user's next action: rejected, because the deletion of data whose consent ended would then depend on the user acting again.
- Fail the whole start when the names delete fails: rejected, because one locked file would stop all updates of the usage history for the session, with only a log line to show it.
- Retry on a timer while the app runs: rejected, because it adds moving parts and gains nothing over the next start.
- Let the writer finish it: rejected, because the writer never deletes.

### Passages this changes

- The amendment of #580, "At start": the list of steps gains step (3b), and "Nothing else is deleted at start" now has one more exception, a recorded withdrawal of `agent-names`.
- The amendment of #639: step (3) is followed by step (3b) in every state it runs in.

### Consequences of this amendment

- Names of a withdrawn `agent-names` do not outlive the next start, unless a file stays locked, and then they are tried again at every start.
- A user who withdrew the names and sees that the withdrawal did not finish gets the same result by restarting the app as by withdrawing again.
- An unreadable journal whose file time was changed by a restore or copy tool can be deleted too early or kept too long; the first costs metric after-images that are derived again from the transcripts, the second is finished by the next give or withdrawal. The owner accepted the same rule for the give.
- The code that does this is in the pull request of #608.

## Amendment 2026-12-24: the stored history keeps only figures with a current purpose, and a withdrawal also deletes the folder codes and their key (#728)

This amendment appends to the record above and rewrites none of it. Where it changes a passage of an earlier part, it names the passage. The decisions marked as the owner's were made on 2026-12-24 (#728). They are the owner's choices on scope, not legal conclusions.

### What a row holds (changes "Record schema", "Fields added to the record schema" and "Harness fields at slice grain")

The owner decided that a field without a purpose today is not stored, and that hook runs and failures stay.

- A row holds: its identity (`contributionId`, `source`, `sessionId`), `day`, `model`, the session-total kind on a total row, the five token fields, `toolCalls`, `toolFailures`, `skillInvocations`, `subagentInvocations`, `hooks`, `hookFailures`, `projectHash`, `saltId`, `harnessUsed` and `schemaVersion`.
- No longer stored: `costUsd`, `costPremiumRequests`, `costNanoAiu`, `costLabel`, `cliVersion`, `permissionDenials`, `userTurns`, `assistantTurns`, `subagentAssistantTurns`, the request count of a per-model total, `harnessEvidence`, `harnessVersion` and the read kind.
- `harnessUsed` (yes or no) replaces `harnessEvidence` and `harnessVersion`. For Claude Code it is yes for the activation row and for an event inside a version window; for Copilot CLI it is yes only when the event itself shows the harness.
- This changes "Harness fields at slice grain" (amendment of #562): the stored history holds no harness version, so no view of it can split by version, the rule for a slice with more than one version no longer applies, and the plan to make the version part of the slice identity (#563) has no stored field to build on.
- The kind of read is still worked out as the amendment of #562 decides, and still decides whether a stored value may be lowered, but it is not written to any file. This changes "The kind of read is stored on each row as `readKind`" (amendment of #562) and "The row's revision provenance records which kind of read wrote it" (amendment of #544). An incomplete read can turn `harnessUsed` from no to yes, never back; a complete read replaces it.
- A user turn and a permission denial add no counter, but still create the row of their day, as a prompt or a turn does for Copilot CLI, so that a session with nothing else still counts.

### Session totals and the row without a model (changes "Session totals")

- The `premium-requests` and `nano-aiu` total rows are no longer written. A `model:<model>` row stays, with its kind, model and day and no figures. This changes the session-total passages of the amendments of #544 and #562. No cost of a `session.usage_record` is stored either.
- One row is added: when Copilot CLI reported premium requests or usage units in a session, the session started at or after the Clear time, and it has no other row on its start day, one row without a model is written on that day with every measure empty (not available, never 0). Without it, such a session would drop out of the session count.

### Hooks (changes the `hooks` and `hookFailures` line under "Measure fields")

- A Claude Code hook row of the type `hook_blocking_error` or `hook_stopped_continuation` counts in `hooks` and not in `hookFailures`. `hook_cancelled` stays a failure. A `stop_hook_summary` row stays uncounted in both.
- No figure for blocks is stored (the owner's decision). It is not established which rows Claude Code writes for each way a hook can block an action, so a figure built on these two row types could read zero while hooks do block, and a wrong figure that gives no sign is worse than none, above all in a consent text. Adding one later means a new stored field and a new consent question.
- Copilot CLI gets no block figure either: a hook run counts as failed when Copilot records it as unsuccessful, and as an ordinary run otherwise.
- The rate stays `hookFailures / hooks`, over the runs that the CLI recorded. The live Harness and session pages still count the two Claude Code row types as failed; that changes in #732, before the same release, so that "as `HarnessPage.tsx:85` does" stays true.

### The app's own sessions (adds to "The exclusion removal deletes name rows")

This adds to the amendment of #639. The removal, its journal and the pauses stay as they are; which sessions it reaches is wider.

- Every id in `excluded-sessions.json` is removed from the history, for both sources, also when its transcript is gone.
- A session in one of the app's own working folders (of a skill analysis or a Copilot CLI report run) stays hidden from every list and total, is removed from the history, and has its id added to that file. A failed write is logged by the type of the exception only and tried again at the next refresh.
- Each Copilot CLI run that the app starts (a report or a skill analysis) records its session id there after the check that no session has it and before the process starts. When it cannot be recorded, the run does not start.
- So `excluded-sessions.json` holds more than the ids of report forks: also the ids of these runs and working-folder sessions. They are ids only, without a source. A Clear and a withdrawal do not delete the file.
- A session whose id is not recorded stays in the history when its transcript is gone before the app could remove it.

### Folder codes and their key at a withdrawal (changes "Clear, withdraw and consent loss" and "The withdrawal of `usage-history`")

The owner decided that a withdrawal of `usage-history` also deletes the codes of the confirmed session folders and the key that makes them (`folder-confirmation.key` in the data root, with its temporary file). This adds to "A withdrawal of the history consent deletes the history data" (amendment of #544) and to the two steps of the amendment of #562.

- The one durable write that records the withdrawal also empties the `folders` list of every folder confirmation of `usage-history` in `consents.json`. The answer, its time and the emptied list stay, so the record still says that a confirmation was given, and when.
- **This changes a field of an earlier answer, although ADR-0021 calls the list of answers append-only.** The matching sentence in ADR-0021 is added under #654.
- The key is deleted last, after the history and the consent files renamed aside, so that a key that cannot be deleted does not stop the history from being deleted. The withdrawal then stays recorded and reports that it is not finished.
- A start with a recorded withdrawal repeats this. A give of `usage-history` after a withdrawal finishes it before a new key is made, so an old key is not used again; when the key cannot be deleted, no give is recorded.
- A Clear and a withdrawal of `agent-names` keep the codes and the key.

### `schemaVersion` stays 1

The fields change and `schemaVersion` does not, and there is no migration code. No released version (1.11.1 and earlier) has a route or screen that records the consent, so none has stored a row; only test installs hold rows of the earlier shape. Such a row stays readable, with `harnessUsed` read as no. Its dropped fields leave the file only when that month file is written again, and earlier `premium-requests` and `nano-aiu` rows stay until a delete removes them. A build from before this change cannot read a row written after it.

### Consequences of this amendment

- Less is stored about the user's sessions. A later view that needs a dropped figure needs new storage, a new purpose and a new consent question first, and has no history before that.
- Stored hook failures of Claude Code and the live Harness and session pages differ until #732 lands. Owner: the repository owner. Trigger: before the release that holds this change.
- On a test install, a row stored before this change can keep an earlier failure count and dropped fields when no later complete read changes it. Switching usage history off and on again removes such rows. Owner: the repository owner. Trigger: before the release.
- This amendment does not change the consent texts, `docs/metrics.md` or the other documents; they are updated in the pull request of #728 before it leaves draft. Owner: whoever implements #728. Trigger: that pull request.
- The code that does this is in the pull request of #728.

## Amendment 2026-12-28: per-prompt rows are not stored in the month files (#619)

This amendment appends to the record above and rewrites none of it. The storage design of the developer-insights kinds is in the amendment of 2026-12-28 of ADR-0021 (#619). It rests on the owner's decisions recorded there, which are choices on scope, not legal conclusions.

- Per-prompt rows are not stored in the month files; they have their own folder. So the retention and the per-kind rewrite of the month files that the amendment of #248 gives for per-prompt rows do not apply to them.
- This answers the open point of the amendment of #544 on where the delete of one consent kind stops and another begins.
- The global "Delete all" of the amendment of #562 stays with the Settings issue. The delete of the developer-insights kinds, "Delete all insights data" included, is not that action.

## Amendment 2026-12-29: the usage history is kept for the period the user sets (#879)

The amendment of #879 in [ADR-0021](0021-store-developer-insights-in-sqlite-next-to-the-metric-jsonl-files.md) records the owner's decision of 2026-12-29: the user sets how long the app keeps data, including never cleaning up. It is one setting, 3, 6, 12 (the default) or 24 months, or never. It is the owner's choice on scope, not a legal or GDPR conclusion, and no human privacy review took place. Nothing of it is built yet (#894). This amendment states what changes for this record; the text above stays as it is.

- **Metric contributions and name rows** are kept for the chosen period, and the name rows follow the metric rows. Under "never" nothing is removed by age.
- **History stored under the released "no time limit" text** is removed by age only after the user accepts the new consent text. A user who declines it loses nothing automatically, and may still choose a period after seeing how much will be removed and confirming.
- **A longer period** adds no older rows that are not stored, whether removed or never stored: it applies to what is still stored, and the app does not re-read old transcripts by itself for it. This limits "Back-fill on first run" and the later back-fill rules, with one exception that the drafting agent settled from earlier decisions, open to the owner's objection: a grant of `usage-history` after its withdrawal still back-fills, within the chosen period ("A grant of `usage-history` after its withdrawal" above), so rows a shorter period removed can come back that way. Accepting a new consent text without a withdrawal restores nothing removed by age (#562).
- **The period counts from the row's `day`.** The owner did not answer which date counts. It is the only date a stored row has (no row carries a write time), so the drafting agent settled it, open to his objection.
- **Changed passages:** in the Prologue, "a store that grows until the user clears it"; in Consequences, "Keeping data forever means the store grows until the user clears it"; "Retention policy" ("Default: **keep forever.**", "is never auto-pruned" and "No time-based auto-deletion is added"); in the amendment of #248, "holds only for the metric contribution rows, which stay until cleared" and the 12 months for per-prompt rows, which now follow the setting; and every later passage that says the metric rows or the name files are kept until cleared or withdrawn. Clear, withdrawal and delete work as before. Copies of an unreadable consent record that were renamed aside belong to the consent record, which is outside the setting.
- **Consequence:** the purpose of this store, history that outlives the CLIs' own retention, now reaches as far as the period the user chose.

## Amendment 2026-12-31: a withdrawal of agent-names deletes a journal that stays unreadable (#590)

This records an exception that the owner decided on 2026-12-20, for privacy, and that the code already follows (#583). It is the owner's choice on scope, not a legal conclusion. The text above stays as it is.

- **What happens.** When `agent-names` is withdrawn and the journal `snapshots/write-pending.json` cannot be read, the store deletes the whole journal: it may hold name parts, and those cannot be separated from the rest. A read that fails with an I/O error is first tried once more, to tell a transient failure from a persistent one. Text that does not parse and a refused access are not tried again.
- **What is lost.** The metric after-images of a write that was in flight. A later pass derives them again from the session files, while those exist.
- **What stays the same.** A journal that can be read, at the first or the second try, only loses its name parts. A journal or temp file that is provably not the app's own stays (#695).
- **A failed delete** of the journal or of its temp file makes the withdrawal fail, so it never reports success while a name may still be on disk.
- **The rejected option:** wait with the withdrawal until the journal can be read. It lost because a name could then stay on disk after the user withdrew.

Passages this qualifies:

- The amendment of #544, "Withdrawing `agent-names` deletes only the names": in this one case the metric parts of the journal go too.
- The amendment of #580, "a withdrawal of `agent-names` removes its name parts": a journal that stays unreadable is deleted whole.

The amendment of #608 applies the same rule when a recorded withdrawal is finished later, with its own limit on the age of the journal.

## Amendment 2027-01-01: a late start-up for a consent record that cannot be used, and a Clear that deletes the key for confirmed folders (#924)

- **A late start-up.** When the start fails because the consent record cannot be opened or is from a newer version, it finishes a pending Clear and nothing else. The writer then tries the start again before a pass, at most once a minute, and stores nothing until it has run to the end. A new project key is refused for as long. In every other case the order of #639 stays: a recorded withdrawal first.
- **Passages of #608 this qualifies:** "Every other failure of start stops it as before, and the writer then runs no pass until the next start", and the rejected options "Retry on a timer while the app runs" and "Let the writer finish it". The exception is only a start that failed because the record could not be used.
- **Consent loss and a declined re-ask.** While the record cannot be opened or is from a newer version, the app does not ask again.
- **A Clear after a withdrawal** of `usage-history` also deletes the key for confirmed folders, and is available while that key is left.
