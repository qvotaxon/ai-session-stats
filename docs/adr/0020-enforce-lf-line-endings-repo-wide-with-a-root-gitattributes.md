# ADR-0020 – Enforce LF line endings repo-wide with a root .gitattributes

## Status

Accepted (2026-12-07)

## Prologue (Summary)

In the context of every checkout of this repository (the Windows and Linux CI jobs, and contributors on Windows with `core.autocrlf=true`), facing CRLF line endings committed outside `apps/frontend` (#310 committed `scripts/issue-planning.mjs` with CRLF, and one backend test file is stored with CRLF), we decided for a root `.gitattributes` with `* text=auto eol=lf` plus a one-time renormalisation, to achieve LF blobs and LF working copies everywhere from one rule that matches `.editorconfig`, accepting that the Windows CI jobs now see LF and that existing checkouts need a one-time refresh.

## Discussion (Context)

[ADR-0012](0012-scope-lf-line-endings-to-the-frontend.md) scoped `* text=auto eol=lf` to `apps/frontend` and left the rest of the repository to each contributor's `core.autocrlf`. Its Consequences named the trigger for this ADR: CRLF problems appearing elsewhere, or the Windows jobs shown to check out with LF. The first has happened (#310). The `.editorconfig` already sets `end_of_line = lf` for all files, and Prettier's default `endOfLine` is `lf`, so the repository rule agrees with every existing tool setting.

Forces and findings:

- ADR-0012's open question is answered: the Windows CI runners check out with CRLF today (see the comment in `scripts/tests/issue-planning-workflow.test.mjs`). The Windows jobs `backend`, `scripts` and `release-validation` will therefore see LF after this change.
- Everything that ships is already LF. The release archive is built on Linux, so every shipped script is LF. The installer job packages files from that archive and reads only `scripts/installer/SessionInsights.iss` from its own Windows checkout.
- The repository tests and scripts already accept both line endings (`\r?\n` patterns, explicit `\r\n` in generated `.cmd` fixtures).
- No tracked `.cmd`, `.bat`, `.sh`, or binary file needs an exclusion. Measured on `origin/main`, the renormalisation touches exactly one file: `apps/backend/tests/Application.Tests/SessionInsightsOptionsTests.cs`.
- Non-goal: a CI guard for line endings, a `.git-blame-ignore-revs` file, and a change to any workflow.
- Unknown: whether ISCC (Inno Setup compiler) accepts an LF `SessionInsights.iss`. It is only compiled by the `installer` job of `package-release.yml`, which runs on the release-please preview after merge.
  > TODO: confirm that the `installer` job is green on the first release-please preview after the merge.

Options considered:

- **Keep the frontend-only scope (ADR-0012).** Rejected: it is the cause of #310. Nothing outside `apps/frontend` stops a Windows checkout from committing CRLF.
- **Scoped `.gitattributes` files per folder (`scripts/`, `.github/` and others).** Rejected: the same Windows jobs read those folders, so it needs the same verification, and it leaves gaps (`apps/backend`, `docs/`, root files) and several files to keep in step.
- **`* text eol=lf` without `auto`.** Rejected: it forces text handling on any file git would otherwise detect as binary. `auto` with a renormalisation gives the same result more safely.
- **`core.autocrlf false` steps in the Windows jobs.** Rejected: it edits workflows governed by ADR-0013 and leaves contributor machines unprotected, so #310 could recur.
- **README or `core.autocrlf` guidance only.** Rejected: ADR-0012 already rejected it, because it relies on memory.
- **Pin `*.iss text eol=crlf` now.** Rejected for now: it is an exception to explain for a risk not yet shown. It is the rollback if the installer job fails.

## Solution (Decision)

- Make the root `.gitattributes` contain `* text=auto eol=lf` and keep its existing `.github/workflows/*.lock.yml linguist-generated=true` line.
- Delete `apps/frontend/.gitattributes`, because the root rule makes it redundant.
- Renormalise once with `git add --renormalize .`, in a commit of its own that holds only the files whose line endings change.
- Update the README paragraph about line endings to describe the repository-wide rule and the refresh steps.
- Do not add per-type exclusions, `.cmd` or `.bat` rules, a CI guard, or a `.git-blame-ignore-revs` file. Do not change any workflow.
- If the `installer` job rejects an LF `SessionInsights.iss`, add `*.iss text eol=crlf` to the root `.gitattributes` (and renormalise that file) before any stable release.

## Consequences (Results)

- Positive: new clones and worktrees get LF everywhere, whatever the contributor's `core.autocrlf`. A conflict resolved in a Windows editor and committed with `core.autocrlf=false` can no longer store CRLF, which closes the #310 failure mode.
- Positive: one rule replaces a scoped one, and it matches `.editorconfig`.
- Negative: the Windows CI jobs now check out LF. Owner of the check: the pull request's own CI run, which must be green on `backend`, `scripts`, `frontend` and `release-validation` before merge.
- Negative: existing checkouts keep CRLF working files until refreshed, and may list files as modified without a content diff until then. Trigger and owner: each contributor, once, from a clean tree (`git rm -r -q --cached .`, then `git reset --hard`), or by re-cloning. The README says how.
- Negative: an open pull request branch that edited the renormalised file can conflict. Trigger: a merge conflict after `git merge origin/main`. Owner: the branch's author, with `git merge -X renormalize origin/main`, then `git add --renormalize .` as a separate commit if anything changes.
- Follow-up, trigger and owner: the code review's line-ending check (`git ls-files --eol` shows no `i/crlf` or `i/mixed`) stays in force for every pull request until the first post-merge installer preview is green and every pull request that was open at merge time has merged `origin/main`. Owner: the repository owner decides when it ends.
- Follow-up, trigger: if the post-merge `installer` job fails on the `.iss` file, the owner opens a pull request with the `*.iss text eol=crlf` rollback above.
- This decision is reversed by reverting the `.gitattributes` commit. The renormalised LF blobs can stay, since they are valid under any rule; a superseding ADR records the reversal.

## Amendment 2026-12-07: ISCC accepted the LF installer script on the first release after the rule (#323)

Issue #323 asks for this amendment, which answers the open question in the Discussion above (whether ISCC accepts an LF `scripts/installer/SessionInsights.iss`). It changes none of the text above, including the `> TODO: confirm` line and the Follow-up bullets that name the installer check.

The first stable release after the rule landed, v1.8.3, was published on 2026-12-07 from release PR #299. Tag v1.8.3 points to commit 9268588, whose root `.gitattributes` contains `* text=auto eol=lf`. Release workflow run 47801806028 succeeded in all jobs (build, installer, attest-archive, attest-installer, publish). In the `installer` job ISCC compiled `scripts/installer/SessionInsights.iss` and logged `Successful compile`, and `gh release verify v1.8.3` reported the release as verified. The `installer` job is the only place the installer compiler runs. So ISCC accepted an LF installer script on that run, the `*.iss text eol=crlf` rollback was not needed, and it stays the documented fallback only if a later run fails.

Limits of this check: the job log does not name the line ending of the `.iss` file as checked out on the runner, so that it was LF is inferred from the root attribute, which applies to it. The release's immutability flag was not read; the `publish` job verifies it itself. Whether the owner ends the code review's line-ending check named in the Consequences stays the owner's decision.
