# ADR-0034 – Check text for private data before it is published

## Status

Accepted (2026-12-31).

## Prologue (Summary)

In the context of a public repository to which people and local AI agents publish commits, branches and pull requests all day, facing private environment details that slip into that text and cannot be fully taken back, we decided for one small scanner of our own that runs in git hooks before publication and in a CI check after it, to achieve a guard that works without anyone remembering a rule, accepting that it finds only known shapes and the names on the owner's own list.

## Discussion (Context)

- `AGENTS.md` forbids local paths, names, client names, e-mail addresses and tokens in public text. That rule depends on every agent and person remembering it.
- Published text stays reachable: GitHub keeps the edit history, sends notifications by e-mail, and others archive public repositories. A check that runs only after publication is too late to prevent a leak.
- The owner's own names must be findable, but a public list of them, or of their hashes, would itself be the leak. Short names are easy to recover from a hash.
- A check that prints what it found repeats the leak in a public CI log.
- Non-goals: existing public content, scheduled scans, repairing or hiding text automatically, and the hooks for the AI command-line tools, which are part B of #128.

Options considered:

- **Only the written rule.** Rejected: it costs nothing, but it is what we have, and it stops nothing when it is forgotten.
- **A third-party secret scanner.** Rejected: such scanners aim at tokens, which GitHub's own secret scanning and push protection already cover here, and it would add a dependency for the part that matters less.
- **A list of forbidden terms, or their hashes, in the repository.** Rejected: it publishes what it should protect.
- **Only a CI check.** Rejected: it reports after publication. It stays as the second layer, for clones without the hooks.
- **A scanner of our own, with general shapes in the repository and the owner's terms outside it.** Chosen.

## Solution (Decision)

- One Node script without packages, `scripts/check-private-data.mjs`, holds all rules. The git hooks and CI call the same file.
- The repository holds only general shapes, such as a user-profile path or an e-mail address. The owner's terms come from a file in git's own folder of the clone and, in CI, from the secret `PRIVATE_DATA_TERMS`.
- A finding names its category and location, never the value. An error is never a pass: the script then ends with exit code 2.
- The `commit-msg` hook checks the message, the author and the staged lines. The `pre-push` hook checks each new commit by itself, because a line that a later commit removes is published all the same.
- CI runs on `pull_request`, never on `pull_request_target`, and checks added lines only, so existing content does not turn it red. A line that a later commit of the same pull request removed gives a warning and no failure, because the branch cannot undo its publication.
- CI reads the text from the event file, not from environment variables, because a job log prints those. It checks the addresses of commits but not the names: a commit made on the web carries the owner's public profile name.
- A pull request from a fork gets no secret and runs only the general shapes.
- False alarms go in a public allowlist by category and exact path, with a reason. The script checks that list for private values, and refuses an entry for an owner term.
- The owner installs the hooks with `scripts/install-private-data-guard.mjs`. It copies the guard into git's own folder, so that worktrees with an older branch are covered, and it refuses to replace other hooks.
- We will not store the terms in the repository in any form, change user or system configuration, or edit or delete published text automatically.

## Consequences (Results)

- Positive: a private path, address or listed name is stopped before it leaves a clone with the hooks, whoever or whatever makes the commit.
- Positive: every pull request is checked after publication with the same rules, also one from a clone without the hooks.
- Negative: the guard does not see issues, comments or text typed on the web, and does not know a name that is not on the list.
- Negative: the installed copy does not update itself. The owner runs the installer again after a change of the guard.
- Negative: a private value in a commit message that is already pushed keeps the check red, because branches are not force-pushed. The owner then decides what to do.
- Follow-up: the owner installs the hooks, fills the list of terms and creates the secret, when part A merges.
- Follow-up: the owner makes `private-data` a required check after five green pull requests or one week.
- Follow-up: the hooks for the AI command-line tools, part B of #128, after its open questions are answered.

## Amendment 2026-12-31: a hook for AI tools and a check of issues and comments (#128)

Part B of #128 added two layers after this record was written. The decision above stays as it is. This amendment says what the layers do, and which sentences they change.

- **A hook for AI tools (#940).** Claude Code, the Copilot CLI and Copilot's cloud agent run `scripts/private-data-agent-hook.mjs` before a tool call. It uses the rules of the same scanner, and refuses a call that would publish private text to this repository or skip the git hooks. In the cloud agent it does not know the owner's terms.
- **A check of issues, comments and reviews (#941).** The workflow `Private data in issues and comments` checks this text right after the owner's account published or edited it, also when it was typed on the web. It only reports. Text by anyone else is not checked, because the result would let them guess the owner's terms.
- **What this changes above.** The guard now also sees text that is not in a pull request. The hook for AI tools checks what these tools send to GitHub before it is published, also for issues, comments, discussions, releases and commit comments. Text that is typed on the web or posted by a script is seen only after publication, and only in issues, pull requests, comments and reviews. The non-goal and the follow-up about the hooks for the AI command-line tools are done, and so is the follow-up about installing the hooks, the list of terms and the secret.
- **Still open.** The owner makes `private-data` a required check. It was green on more than five pull requests when this amendment was written.
