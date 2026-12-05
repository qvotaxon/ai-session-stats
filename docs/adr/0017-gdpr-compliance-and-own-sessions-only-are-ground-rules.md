# ADR-0017 – GDPR compliance and own-sessions-only are ground rules of the app

## Status

Proposed (2026-12-05). Becomes Accepted when the #169 pull request merges.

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
- Keep own sessions only as the scope that keeps GDPR compliance true: the tool only reads the transcripts of the user running it, so it never reads, collects or analyses other people's session transcripts.

What we will not do:

- Add code, features, docs or examples that read, collect, upload, aggregate or compare other people's session transcripts, even as an option or behind a flag.
- Ship a change that cannot meet the GDPR.

## Consequences (Results)

Positive:

- The boundary is written where people and agents read it, and reviewers can cite it.

Negative:

- Team-level views of usage are ruled out until the owner decides otherwise in a new ADR.
- The rules are text. Nothing in CI checks them.

Follow-ups:

- Open question: how compliance is checked in practice, for example a checklist in the pull request template for changes that touch stored or exported session data. Owner: the repository owner. Trigger: the first pull request that changes what session data is stored or exported, or the owner's decision before then. This pull request adds no checklist.
