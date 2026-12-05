# ADR-0017 – GDPR compliance and own-sessions-only are ground rules of the app

## Status

Accepted (2026-12-05)

## Prologue (Summary)

In the context of ai-session-stats, a tool that reads AI session transcripts, facing the fact that "only the user's own sessions" was a habit of use and not a rule the app or the repository enforces, we decided for two written ground rules, always full GDPR (AVG) compliance and own sessions only, stated as requirements of the app and as hard rules for AI agents, to achieve that no feature quietly widens the tool to other people's transcripts and that every change is judged against the GDPR, accepting that requests needing other people's transcripts are refused until the owner settles the GDPR and works council questions.

## Discussion (Context)

A reviewer of another project's pull request asked whether the tool analyses only the user's own session transcripts or also those of colleagues. If it were the latter, the GDPR and the works council agreement would apply. The answer given is: only the user's own sessions, on a personal account. Until now that was a fact about how the tool is used, not a principle that the app or the repository holds anyone to.

Forces:

- Session transcripts can contain personal data, of the user and of anyone named in the conversation.
- The tool is built and changed with AI agents, which follow written instructions and will otherwise not know the boundary.
- A feature that reads other people's transcripts raises GDPR and works council questions that need an owner decision, not a code review comment.

Requirements: the two rules apply to every feature, dependency, export and integration. Non-goals: this ADR changes no code and adds no technical enforcement; it does not decide the lawful basis for any specific processing.

Options considered:

- Keep it a fact about how the tool is used. It lost because nothing stops a later change, human or agent, from widening the scope.
- An instruction for AI agents only. It lost because the rule belongs to the app and to everyone who works on it, not only to agents.
- Allow other people's transcripts behind a flag or an opt-in. It lost because the code to read them would exist, and the stop-and-ask must come before any such code.

## Solution (Decision)

What we will do:

- Write both rules as requirements of the app in the README: always fully compliant with the GDPR (AVG), and own sessions only.
- Write both as hard rules for AI agents in `AGENTS.md`, which `CLAUDE.md` imports.
- Treat any request that needs other people's transcripts as a stop-and-ask for the owner. The owner's answer settles scope questions, never GDPR compliance.
- Carry a privacy checklist item in the pull request template (`.github/pull_request_template.md`) for changes that touch session data. It asks the author to confirm that the change reads, stores, exports or sends only the running user's own session data, and, where personal data is touched, to say in the pull request text how the GDPR is met. A change that touches no session data ticks it as not applicable.
- Keep own sessions only as the scope that keeps GDPR compliance true: the tool only reads the transcripts of the user running it, so it never reads, collects or analyses other people's session transcripts.

What we will not do:

- Add code, features, docs or examples that read, collect, upload, aggregate or compare other people's session transcripts, even as an option or behind a flag.
- Ship a change that cannot meet the GDPR.

## Consequences (Results)

Positive:

- The boundary is written where people and agents read it, and reviewers can cite it.
- Every pull request prompts its author to check session-data changes against both rules, and gives the reviewer something concrete to check.

Negative:

- Team-level views of usage are ruled out until the owner decides otherwise in a new ADR.
- The rules and the checklist item are text. Nothing in CI checks them, and an author can tick the item wrongly.

Follow-ups:

- Decide whether to enforce the checklist item in CI. Owner: the repository owner. Trigger: the first pull request that touches session data and misses the item, or the owner's decision before then. > TODO: confirm whether the owner wants CI enforcement at all.

## Amendment 2026-12-05: CI enforces the privacy checklist item (#271)

The owner decided to enforce the privacy checklist item in CI, which settles the follow-up above. The `pr-privacy` check (`.github/workflows/pr-privacy.yml`, `scripts/check-pr-privacy.mjs`) runs on every pull request when it is opened, edited, synchronised or reopened. It fails unless the body holds exactly one privacy line, that is a line that starts with `- [ ] Privacy (ADR-0017):` or the ticked form, at the start of the line and outside code blocks and HTML comments, and that line's box is ticked (`[x]` or `[X]`). A ticked box means either that the change complies or that it touches no session data; the check does not tell the two apart and does not judge whether a change meets the GDPR. Two kinds of pull request are exempt, because their bodies are generated: Dependabot pull requests, exempt by author, and release-please pull requests, exempt by coming from this repository's own release branch (a fork's branch of the same name is not exempt). Whether the check is a required status check is the owner's ruleset setting. Checking which paths touch session data (Option B in #271) is not part of this amendment.
