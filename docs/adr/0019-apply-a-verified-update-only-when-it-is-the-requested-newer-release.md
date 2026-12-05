# ADR-0019 – Apply a verified update only when its application version is the requested release and newer than the installed one

## Status

Proposed (2026-12-05). Becomes Accepted when the #272 pull request merges.

## Prologue (Summary)

In the context of the tray updater installing a release archive whose build provenance it has verified (ADR-0015), facing the fact that provenance identifies the workflow and runner that built an archive but not which release the archive is, we decided for binding the verified archive to the requested release by requiring that its application version equals the requested release, refusing a release that is not newer than the installed version, and pinning the build source ref to `main`, to achieve an update that installs exactly the release it was asked for and never moves the installed version backwards, accepting that an update is refused when the version cannot be read and that the source-ref pin must change in the same pull request if release builds ever stop running on a push to `main`.

## Discussion (Context)

ADR-0015 made provenance verification mandatory and decided what happens when the verifier is missing or fails. This ADR supplements it and does not replace it: everything ADR-0015 decided still holds, and this one adds rules for what the updater does after a verification succeeds. ADR-0005 already states that the tray never offers a downgrade; this ADR makes the updater itself enforce that instead of relying on its caller.

- Before this change the updater passed `--repo`, `--signer-workflow` and `--deny-self-hosted-runners` to `gh attestation verify`. That proves the archive was built by the packaging workflow on a GitHub-hosted runner. It does not say from which ref the build ran, and nothing compared the version inside the archive with the release the updater was asked to install.
- Release builds run on a push to `main` (the release workflow's `push` trigger on `main`), so the attestation's source ref is `refs/heads/main`. `scripts/install.ps1` already pins `--source-ref refs/heads/main` for the same reason. A `refs/tags/<tag>` pin would reject every release.
- The build stamps the release version into the application (`-p:Version="$version"`), and the archive is covered by the attestation, so the version resource of `app\SessionInsights.Web.dll` cannot change without failing verification.
- Verified facts: the DLL's `ProductVersion` reads `1.8.1`, `1.7.0` and `1.8.1-preview` under Windows PowerShell 5.1 for the genuine v1.8.1, v1.7.0 and 1.8.1 preview archives. `--source-ref refs/heads/main` verifies the genuine v1.8.1 and v1.7.0 bundles, and a different ref fails with the ref-mismatch message.
- Constraint: the version comparison has to run after extraction and before anything is stopped or replaced, so a refusal leaves the install and the tray as they were.
- Non-goals: signing the release with Authenticode, changing how the tray decides what to offer, and changes to how releases are published (#155, #158).
- Rejected, pin the source digest of the tag's commit (`--source-digest`) as the main fix: it needs an extra API call and a new failure mode, and it trusts a tag that is mutable unless releases are immutable. It does not by itself say that the archive carries the requested version. It stays possible later as additional hardening.
- Rejected, rely on immutable releases alone: it is a repository setting that only covers releases published after it was enabled, and the updater would still not check what it installs. It stays a release-process control (#155).
- Rejected, compare the running server's `/version` with the requested release after the swap: it detects the mismatch only after the old app has been stopped and replaced and depends on the rollback path. Reading the version from the extracted archive detects it before anything stops.
- Rejected, a separate version file in the archive: it duplicates the version resource that is already covered by the attestation and adds one more release artifact.
- Rejected, `gh release verify-asset`: it needs the network and the API, and it covers only releases that have a release attestation.
- Rejected, a ref on the `--signer-workflow` value instead of `--source-ref`: `--source-ref` is the flag that `scripts/install.ps1` already uses for the same pin, so one flag serves both scripts. > TODO: confirm whether `--signer-workflow` can express the same pin.

## Solution (Decision)

- After the provenance verification and before anything is stopped or replaced, the updater reads the application version of the installed `SessionInsights.Web.dll` and requires the requested release to be newer by the tray's rule: a preview `X.Y.Z-preview` may update to the stable `X.Y.Z`. An installed version that cannot be read or has another format refuses the update with a message that says to run the latest Setup once.
- After extraction and before the swap, the updater reads the application version of the extracted `app\SessionInsights.Web.dll`, ignores any `+` build metadata, and requires it to equal the requested release without its leading `v`, by ordinal comparison. A missing DLL is refused by the archive completeness check.
- `gh attestation verify` gets `--source-ref refs/heads/main`, on the pinned-root call and on the live-root retry, as `scripts/install.ps1` does. The comment in the script says why: release builds run on a push to `main`.
- Every refusal ends with "so the update was not applied", leaves the install untouched and restores the tray, as in ADR-0015.
- The README's manual verification commands pass the same flag, and it says what the updater checks.
- We do not add a switch that turns any of these checks off, we do not change `scripts/tray.ps1`, and we do not add a source-digest pin, a version file or a check after the swap.

## Consequences (Results)

- Positive: an update installs exactly the release it was asked for, and the installed version only increases, even when the updater is started with a hand-picked tag.
- Positive: the checks need no network, so they add no new failure mode and no rate-limit use.
- Negative: an update is refused when the installed or archive version cannot be read, for example for a damaged file; the user runs the latest Setup once.
- Negative: if release builds ever stop running on a push to `main`, every update is refused until the pin changes. Trigger: any change to the release workflow's trigger (owner: the author of that change) must change the `--source-ref` value and the README commands in the same pull request. A readiness test pins the push-to-`main` trigger and the version stamp.
- Negative: the check reaches an install only through the updater installed on it. The tray launches a copy of the installed updater, so the update that delivers this change is run by the older updater, and the checks apply from the update after it. Trigger: the release after the one that contains this change is the first that is checked.
- Follow-up: > TODO: confirm whether to add a source-digest pin as further hardening (owner: the repository owner; trigger: a decision in a follow-up issue). It is not part of this decision.
- See also [ADR-0015](0015-refuse-updates-whose-provenance-cannot-be-verified.md) and [ADR-0005](0005-tray-self-update.md).
