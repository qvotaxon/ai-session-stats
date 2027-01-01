# ADR-0019 – Apply a verified update only when its application version is the requested release and newer than the installed one

## Status

Accepted (2026-12-05)

## Prologue (Summary)

In the context of the tray updater installing a release archive whose build provenance it has verified and pinned to the release tag's commit (ADR-0015 and its 2026-12-04 amendment), facing the fact that the updater never compared the application inside the archive with the release it was asked to install and enforced "newer than installed" only in its caller, we decided for two offline checks in `scripts/update-release.ps1`, that the archive's application version equals the requested release and that the requested release is newer than the installed application version, to achieve an update that installs exactly the release it was asked for and never moves the installed version backwards, accepting that an update is refused when either version cannot be read and that the checks reach an install only through the updater already installed on it.

## Discussion (Context)

ADR-0015 made provenance verification mandatory, and its 2026-12-04 amendment (#223, implemented by #231) pins `--source-digest` to the commit of the release tag, resolved through the GitHub REST API at update time, and `--source-ref refs/heads/main`. This ADR supplements both and does not repeat or change them. ADR-0005 states that the tray never offers a downgrade and lets a preview of X update to stable X; this ADR makes the updater apply that rule itself.

- The version stamp comes from the release build: the packaging workflow passes `-p:Version="$version"` to the publish, and a readiness test pins that line, so the version resource of `app\SessionInsights.Web.dll` is written by the build and covered by the attestation. Observation from a spike under Windows PowerShell 5.1: the DLL's `ProductVersion` reads `1.8.1` for the v1.8.1 archive, `1.7.0` for v1.7.0 and `1.8.1-preview` for the 1.8.1 preview archive.
- The commit pin from #231 binds the archive to the commit of the tag the updater resolved, and depends on that lookup through the API. Reading the version from the extracted archive is a second statement about what the archive is, needs no network and does not depend on the lookup.
- Before this change the "newer than installed" rule lived only in the caller, `scripts/tray.ps1`. The updater, the script that replaces the application, did not compare the requested release with the installed version.
- Constraint: the archive check has to run after extraction and the completeness check and before the server is stopped or anything is replaced. The installed-version check has to run before anything is downloaded. A refusal then leaves the installed application as it was, and the tray, which is already stopped for the update, is restored.
- Non-goals: Authenticode signing, changing how the tray decides what to offer, the release process (#155, #158) and the digest and ref pins of ADR-0015.
- Rejected, compare the running server's `/version` with the requested release after the swap: it detects a mismatch only after the old application has been stopped and replaced, and it depends on the restore path. Reading the version from the extracted archive detects it before anything stops.
- Rejected, a separate version file in the archive: it duplicates the version resource that the attestation already covers and adds one more release artifact to keep in step.
- Rejected, `gh release verify-asset`: it needs the network and the API, and it covers only releases that have a release attestation.
- Rejected, rely on immutable releases alone: it is a repository setting that covers only releases published after it was enabled, and the updater would still not check what it installs. It stays a release-process control (#155).
- Rejected, leave the no-downgrade check to the tray: the tray checks before it starts the updater, but the updater is the script that replaces the application, and a rule that lives only in a caller does not hold for the script that does the work.

## Solution (Decision)

- After the provenance verifier check and before anything is downloaded, the updater reads the `ProductVersion` of the installed `SessionInsights.Web.dll`, cuts it at `+`, and requires the requested release to be newer by the tray's rule: a preview `X.Y.Z-preview` may update to the stable `X.Y.Z`. An installed version that cannot be read or has another format refuses the update with a message that says to run the latest Setup once. A release that is not newer is refused with a message that names both versions. The tray, already stopped for the update, is restored on either refusal.
- After extraction and the archive completeness check, and before the server is stopped or anything is replaced, the updater reads the `ProductVersion` of the extracted `app\SessionInsights.Web.dll`, cuts it at `+`, and requires it to equal the requested release without its leading `v`, by ordinal comparison. A mismatch is refused with a message that names both versions.
- The archive completeness check now also requires `app\SessionInsights.Web.dll`.
- Every refusal of the two version checks says "so the update was not applied" and leaves the install untouched, as in ADR-0015.
- We do not add a switch that turns either check off, we do not change `scripts/tray.ps1`, and we do not change the digest and ref pins, the version stamp in the build or the archive layout. We add no version file and no check after the swap.

## Consequences (Results)

- Positive: an update installs exactly the release it was asked for, and the installed version only increases, whichever script starts the updater.
- Positive: the two checks of this ADR are offline, so they add no network call, no network failure mode and no rate-limit use. The overall update flow still has the tag lookup from #231.
- Negative: an update is refused when the installed or the archive version cannot be read, for example for a damaged file. The user runs the latest Setup once.
- Negative: the checks reach an install only through the updater installed on it. The tray launches a copy of the installed updater, so the update that delivers this change is run by the older updater, and the checks apply from the release after the one that contains this change. Trigger: that following release is the first that is checked.
- Follow-up: if the packaging stops stamping the version through `-p:Version`, the archive check and the readiness test that pins the stamp fail by design, and this ADR is revisited. Owner: the author of that packaging change.
- Follow-up: the tray and the updater each hold the "newer than installed" rule. A change of the version format has to change both in the same pull request. Owner: the author of that change.

> TODO: confirm whether `scripts/tray.ps1` should reuse the updater's check instead of keeping its own copy of the rule (owner: the repository owner; trigger: the next change to the tray's update rule).

See also [ADR-0015](0015-refuse-updates-whose-provenance-cannot-be-verified.md) and [ADR-0005](0005-tray-self-update.md).

## Amendment 2026-12-31: The version check gets one shared place once the updater is .NET (#599)

This settles the TODO that asks whether `scripts/tray.ps1` should reuse the updater's check. The TODO line itself stays as written.

- [ADR-0024](0024-check-for-updates-in-the-server-and-start-them-from-the-dashboard-or-the-tray.md) already answered the part about the tray: the tray no longer holds a copy of the "newer than installed" rule. The two copies are now the server's check and the updater. This also updates the follow-up under Consequences that names the tray and the updater.
- On 2026-12-20 the owner decided that the rule gets one shared place when the updater moves to .NET under [ADR-0028](0028-move-the-tray-the-start-menu-launcher-the-task-scripts-and-the-updater-to-self-contained-dotnet-executables.md), in the shared desktop library of #564. That library exists, but does not hold the rule yet. Owner: the author of the change that moves the updater. Trigger: that change.
- Until then the two copies stay, and a change updates both in the same pull request. The shared test file `scripts/tests/update-version-vectors.json` keeps them in step.
