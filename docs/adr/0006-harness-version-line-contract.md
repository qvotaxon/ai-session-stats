# ADR-0006 – The msdc-harness SessionStart hook prints a fixed version line that Session Insights reads before falling back to the install path

## Status

Superseded by ADR-0026 (2026-12-19). See [ADR-0026](0026-count-one-harness-activation-per-session-start-and-only-from-output-with-harness-evidence.md).

## Prologue (Summary)

In the context of detecting which msdc-harness version a Claude or Copilot session ran, facing a path-regex detection that silently turns into "unknown" when the plugin's install layout changes, we decided for a one-line contract `msdc-harness-version: <name>@<semver>` printed first by the plugin's SessionStart hook and read by Session Insights before the existing path regex, to achieve a version signal that does not depend on the install layout and also works for Copilot, accepting a cross-repository dependency on the msdc-harness hook (#63) and a path-regex or "unknown" result for sessions started by plugin versions before 0.34.1, which do not print the line.

## Discussion (Context)

**Background**

- Session Insights infers the plugin version from the SessionStart hook's recorded stdout by matching `msdc-harness/<semver>/` (`apps/backend/src/Infrastructure/Sessions/HarnessEvidence.cs`, `ClaudePath` and `Claude`). If the plugin or its install layout changes, the result silently becomes `unknown`.
- For Copilot, the version comes only from `skill.invoked` and `skill.invoked_ref` events (`HarnessEvidence.Copilot`, called from `CopilotSessionReader.cs`). A Copilot session that never invokes a skill has no version evidence.
- The hook is `scripts/session-start-doctrine.js` in the **msdc-harness** repository, wired from `hooks/hooks.json` (Claude) and `hooks/copilot-hooks.json` (Copilot). It writes one JSON object to stdout that carries the doctrine twice: flat `additionalContext` (read by Copilot) and `hookSpecificOutput.additionalContext` (read by Claude). The msdc-harness owner offered to add a fixed version line.

**What the transcripts record (checked, not assumed)**

- Claude: the reader takes the SessionStart hook attachment's `stdout` (`HarnessEvidence.Claude`). The stdout is the raw JSON document, so a line break inside `additionalContext` is recorded as the two characters `\n`, and a path separator as `\\`. The existing tests already cover these JSON-escaped forms.
- Copilot: `CopilotSessionReader.cs` reads `hook.start` and `hook.end` events but uses them only for hook counts, durations, failures and blocking decisions; it does not read `output.additionalContext`. A real Copilot session-state file does record it: in `events.jsonl`, the `hook.end` event with `data.hookType` equal to `sessionStart` has `data.output.additionalContext`, already parsed, with real line breaks. Of 126 such events in the author's local Copilot session-state folder (measured on 2026-11-28, not reproducible from this repository), 124 carried an `additionalContext` of up to about 16,000 characters and 2 carried no output. The recorded `output` object holds only the key `additionalContext`.
- Neither transcript records the plugin name or version for a session the hook did not run in, for instance when the plugin is disabled. For those sessions the result stays `unknown`.

**Requirements**

- A signal that is independent of where the plugin is installed.
- The same line on both surfaces, so the parser has one rule.
- Robust to the JSON escaping that Claude's stdout recording introduces.
- Evolvable without breaking older Session Insights builds.

**Non-goals**

- Implementing the emitter (tracked by #63 in this repository, built in the msdc-harness repository) or the parser (#65).
- Detecting the version of a harness that is not msdc-harness.
- Proving that a version caused a failure. The line says which version a session started with, nothing more.

**Options considered**

- **Keep the path regex only.** Rejected: it is the status quo that silently breaks on a layout change, and Copilot's recorded output contains no install path, so it cannot work there.
- **Read the version from the installed `plugin.json` at index time.** Rejected: it reports the version installed now, not the one the session ran. An update between the session and the index run attributes the session to the wrong version.
- **Add a structured key to the hook's JSON output, such as `harnessVersion`.** Not chosen: text inside `additionalContext` is already recorded on both surfaces (checked above), so a second channel adds nothing. Whether Copilot keeps unknown keys in its recorded `output` object was not investigated, because the decision does not depend on it.
- **Rely on Copilot `skill.invoked` events for Copilot.** Kept as the existing evidence, not enough alone: a session without a skill invocation has no version.

## Solution (Decision)

**The line**

- The SessionStart hook prints one line `msdc-harness-version: <name>@<semver>`, for example `msdc-harness-version: msdc-harness@0.29.0`. The emitter takes `<name>` and `<semver>` from the plugin's own manifest (`plugin.json`, else `.claude-plugin/plugin.json`) and prints the line only when the name is letters, digits, `.`, `_` and `-` and the version is strict semver 2.0.0. The consumer accepts the wider `VersionPattern` in `HarnessEvidence.cs`, which is a superset, so every emitted version is accepted.
- It is ASCII, printed first in the `additionalContext` text, once per session start, on both Claude and Copilot, followed by a line break. The first position keeps it ahead of any truncation of the doctrine text that follows. The hook's JSON carries the context twice (flat and under `hookSpecificOutput`), so Claude's recorded stdout contains the line twice with the same value; the first occurrence wins. The header of the msdc-harness hook script (`session-start-doctrine.js`, in the msdc-harness repository) documents a 10,000-character output cap, yet Copilot recorded up to about 16,000 characters, so first position is the safest choice but survival of truncation was not verified for Copilot. The doctrine text that follows must not quote the line.
- On Claude, the hook runs on every session start, resume, clear and compact (the recorded hook name is `SessionStart:compact` for the last); on Copilot this was not measured. A transcript can therefore hold several SessionStart outputs, and each stays one observation, as the reader records them today. The line is read from the `stdout` of a `hook_success` attachment and from the `content` of a `hook_additional_context` attachment. An attachment that holds neither the line nor a path match, for instance another plugin's SessionStart hook output, is counted as today: an activation with evidence `unknown`. The path regex keeps reading `stdout` only, as today. A possible attribution problem in that existing behaviour is noted on #65. The first output that carries the line is the version the session started with.
- msdc-harness prints the line from plugin version 0.34.1 (msdc-harness PR 23769, released). The emitter side of the contract is documented in the msdc-harness repository, in `docs/what-the-hooks-do.md`, section "The version line". When no manifest yields a valid name and version, the hook prints no line rather than a wrong one, and it checks the version as semver 2.0.0.
- The prefix `msdc-harness-version:` is fixed and does not follow the plugin name, so a renamed plugin still prints a line that a consumer can read and compare with its configured name (`HarnessPluginName`, #64).

**How a consumer reads it**

- The consumer reads only the SessionStart hook output the transcript recorded: for Claude the `stdout` of the SessionStart hook attachment (`hook_success`) and the `hook_additional_context` attachment, for Copilot `output.additionalContext` of the `sessionStart` `hook.end` event. It never reads the line from anywhere else in a transcript: the same text appears as quoted content when a session reads a file that contains it, for instance the msdc-harness CHANGELOG or `docs/what-the-hooks-do.md`, and that is not a version signal.
- Within that output it finds the pattern `msdc-harness-version: <name>@<semver>` anywhere in the recorded text, not only at a line start, because Claude records `stdout` inside a JSON string. `<name>` is one or more of `A-Z`, `a-z`, `0-9`, `.`, `_` and `-`; `<semver>` follows `VersionPattern`. Neither class contains a backslash, quote or whitespace, so the escaped `\n` that follows the line ends the match.
- A match whose `<name>` differs from the configured plugin name is ignored, because another plugin may print its own version lines. The first occurrence whose `<name>` equals the configured plugin name wins.
- Precedence: the contract line, then the install-path regex (Claude only), then `unknown`. When both are present the path regex is a cross-check, as the result list below shows.
- Results, from one SessionStart output: the contract version is the one on the first line whose `<name>` equals the configured plugin name, the path versions are the distinct versions the path regex finds, as today:
  - contract line alone: `contract`;
  - path versions alone: one distinct version gives `hookPath`; more than one gives `conflicting` (as today);
  - both present: the contract version equals the single path version, so `contract` (the contract wins); they differ, or the path regex finds more than one version, so `conflicting`;
  - neither: `unknown`, including when the only contract line was ignored for a name mismatch.
  The evidence value `contract` is added next to `hookPath`, `invocation`, `unknown` and `conflicting`.
- For Copilot, the `contract` line and the existing `skill.invoked` version are separate observations. A session start that carries the line yields an observation of kind `activation` with evidence `contract`, so activity after it is attributed to that version like a Claude activation; the skill-invocation observations stay as they are. A Copilot `sessionStart` output without a line for the configured name yields no observation, as today.

**Versioning the line**

- The line is append-only. A new datum is a new key on its own line, `msdc-harness-<key>: <value>`. An existing key never changes its meaning, format or name.
- A consumer ignores any line and any key it does not know.
- A breaking change to the version line is a new key, with the old one printed alongside it for at least one minor release of the plugin, and a superseding ADR.

**What we will not do**

- We will not read the plugin's install directory or `plugin.json` to decide a session's version.
- We will not change the existing evidence values or remove the path regex while older plugin versions are in use.
- We will not guess a version for a session whose SessionStart output was not recorded.

## Consequences (Results)

- Positive: the version signal survives a change of install layout; Copilot sessions get a version without a skill invocation; both surfaces share one rule.
- Positive: `hookPath` and `contract` can be compared on sessions that have both, which shows when the path regex is no longer needed.
- Negative: sessions started by msdc-harness versions before 0.34.1, which do not print the line, stay on the path regex or `unknown`. Copilot sessions started by such versions keep skill-invocation evidence only.
- Negative: the contract is shared across two repositories. A change to the hook's output shape, such as moving the version out of `additionalContext`, breaks the parser unseen unless the line's format is kept.
- Follow-up: the owner and the msdc-harness owner accept or change the format (done: Accepted 2026-12-04, with the format shipped as proposed apart from the reading rule that the line is read only from SessionStart hook output and the first occurrence wins).
- Follow-up: #63 (this repository) tracked the emitter; msdc-harness PR 23769 shipped it in plugin version 0.34.1 (done; #63 is to be closed by the owner).
- Negative: Copilot CLI has been measured once with the 0.34.1 emitter (Copilot CLI 1.0.117, 2026-12-04, n=1, recorded on #65): the `sessionStart` `hook.end` event carries the line first in `output.additionalContext`, once. Not measured: whether the line survives a long doctrine context (the measured context was 6,737 characters) and whether the hook also runs on resume, clear and compact there. The msdc-harness side still lists Copilot CLI as unverified in its own surface record.
- Follow-up: #65 (this repository) implements the parser, adds the `contract` evidence value to `docs/api-contract.md` and the Harness page, and starts reading `hook.end` output for Copilot. Trigger: this ADR is Accepted and #64 is closed (trigger met; #65 is open).
- Follow-up: remove the path regex once the oldest plugin version in use prints the line. Owner: the repository owner; trigger: no session in the index has `hookPath` evidence only.
