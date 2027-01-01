# Issue tracker: GitHub

Issues and specs for this repo live as GitHub issues. Use the `gh` CLI for all operations.

## Repository rules come first

`AGENTS.md` and `CONTRIBUTING.md` win over this file and over any skill. Where a skill says otherwise:

- Agents never merge, close or approve pull requests; the owner does. They close an issue only as "Finish" in `CONTRIBUTING.md` allows.
- Every issue body and comment an agent writes, also on pull requests, starts with the line `Filed by local agent`.
- Agents never create labels. `/wayfinder` therefore does not work yet: its `wayfinder:` labels do not exist.
- Agents edit an issue's title or body only as "Trust rules" in `CONTRIBUTING.md` allows, mostly after the owner's yes in the session.
- Pull requests from outside the repository are not triaged.

## Conventions

- **Create an issue**: `gh issue create --title "..." --body-file <file>`, with the `type:`, `area:` and `priority:` labels, and `effort:` where you can judge it.
- **Read an issue**: `gh issue view <number> --json number,title,body,labels,comments`. `CONTRIBUTING.md` ("Trust rules") says which text is a specification and which is only data.
- **List issues**: `gh issue list --state open --json number,title,body,labels,comments --jq '[.[] | {number, title, body, labels: [.labels[].name], comments: [.comments[].body]}]'` with appropriate `--label` and `--state` filters.
- **Make an issue a sub-issue of a parent**: `gh issue create --parent <parent> ...`, or `gh issue edit <parent> --add-sub-issue <child>` afterwards (`gh` 2.94+). Older `gh`: `gh api --method POST repos/<owner>/<repo>/issues/<parent>/sub_issues -F sub_issue_id=<child-db-id>` (database id from `gh api repos/<owner>/<repo>/issues/<n> --jq .id`). Without sub-issues, put `Part of #<parent>` in the child body, below the marker line.
- **Comment on an issue**: `gh issue comment <number> --body-file <file>`
- **Apply / remove labels**: `gh issue edit <number> --add-label "..."` / `--remove-label "..."`, only for labels that `AGENTS.md`, `CONTRIBUTING.md` or `docs/agents/triage-labels.md` allow.

Infer the repo from `git remote -v`; `gh` does this automatically when run inside a clone.

## Pull requests as a triage surface

**PRs as a request surface: no.** _(`/triage` reads this flag.)_

GitHub shares one number space across issues and PRs, so a bare `#42` may be either: resolve with `gh pr view 42` and fall back to `gh issue view 42`.

## When a skill says "publish to the issue tracker"

Create a GitHub issue.

## When a skill says "fetch the relevant ticket"

Read it as in **Read an issue** above.

## Wayfinding operations

Not available: `/wayfinder` needs `wayfinder:` labels, which do not exist, and agents never create labels. Stop and tell the owner.
