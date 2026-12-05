# ADR-0015 – Refuse every update whose provenance cannot be verified by the bundled verifier

## Status

Accepted (2026-11-29)

## Prologue (Summary)

In the context of the tray updater verifying the build provenance of each release it installs, facing a verification that falls back to the SHA-256 checksum with a warning whenever the verifier is missing, unreachable or unauthenticated, we decided for refusing every update that the bundled verifier cannot verify and no longer using a `gh` found on `PATH`, to achieve a check that an attacker cannot downgrade by removing the bundle or hiding the verifier, accepting that an update can be refused for reasons that are not an attack and that an install without the bundled tools must run Setup again.

## Discussion (Context)

ADR-0014 decided to ship a pinned GitHub CLI and Sigstore trusted root next to the app, outside the folder the updater swaps, and kept the fallback: a release that publishes no bundle, or a machine without a working verifier, was accepted on its checksum with a warning, "until verification becomes mandatory (#147)". That follow-up changes the decision, so the rules in `.github/instructions/adr.instructions.md` call for a new ADR that supersedes ADR-0014 instead of an amendment. This ADR restates what ADR-0014 decided and still holds, and changes the fallback.

- Still holds from ADR-0014: the release build downloads one pinned `gh` (version and SHA-256 in `scripts/tools/gh-pin.json`) and the Sigstore trusted root into a `tools` folder in the release archive; Setup installs it to `%LOCALAPPDATA%\SessionInsights\tools`, outside the `app` folder; the updater runs the installed `gh` by absolute path with the pinned root and, if the pinned root rejects a bundle, retries once with the live root; the tools are replaced only from an archive that was verified, after the new version is healthy, and an archive's tools never verify that same archive.
- Constraint: an attacker who can replace the release archive and its checksum can also delete the bundle asset, so a check that accepts a release without a bundle protects nothing against that attacker.
- Constraint: a verifier that is missing, stalled or unable to start gives no evidence either way, so treating that as "unverified but acceptable" is the same downgrade.
- Constraint: installs that predate the tools have no verifier. Their first update is run by the older updater already on the machine, which cannot verify it; that update installs the tools through the new install script.
- Rejected, keep the checksum fallback with a visible warning (the ADR-0014 behaviour): the warning is the only difference between a verified and an unverified update, and it is the downgrade path this decision removes.
- Rejected, keep a `gh` found on `PATH` as a verifier for installs without the tools: it is not pinned and not tied to the pinned trusted root, and the issue for this change asks for installs that predate the tools to be handled explicitly instead of keeping the fallback for everyone.
- Rejected, refuse only when the bundled verifier reports a failed verification and accept the other cases: a stalled or unstartable verifier would remain a downgrade.
- Non-goals: first-install verification (#101, #154) and the release process (immutable releases, #155 and #158).

## Solution (Decision)

- `Test-ReleaseProvenance` either succeeds or throws. A missing verifier, a missing release bundle, a verifier that does not respond within the time limit or cannot start, and a failed verification all stop the update before anything is extracted or installed, leave the current install untouched and restore the tray, with a message that says the update was not applied.
- The only verifier is `tools\gh.exe`. A `gh` on `PATH` is not used. An install without the tools is told to run the latest Setup once.
- The updater requires the bundle asset of the release; the tray does not offer an update for a release that has none.
- The tools are replaced from an archive only after that archive was verified.
- A release workflow cannot publish a stable release without the attestation jobs and the bundle, and a readiness test pins this.
- We do not add a switch that turns the check off, and we do not change how previews work (they are manual installs and are never offered by the tray).

## Consequences (Results)

- Positive: an attacker who replaces the archive and its checksum can no longer avoid verification by removing the bundle or by hiding the verifier.
- Positive: the user-facing messages say what happened and what to do, and every refusal leaves the install as it was.
- Negative: an update can be refused when nothing is wrong, for example when the verifier does not respond in time; the user retries later, or runs Setup again if the tools are missing or damaged.
- Negative: the first update of an install that predates the tools is still accepted on its checksum, because only the older updater can run it.
- Negative: a stable release published or edited by hand without its bundle, or whose bundle is removed after publication while releases are still mutable, blocks updates until a corrected release is published. The release workflow itself does not publish a stable release without its bundle.
- Follow-up: #154 adds verified first installs through an install script (trigger: the #153 pull request, which publishes the installer bundle, has merged).
- Follow-up: the owner enables immutable releases (decision recorded in #155) once the #158 pull request, which gives each preview its own tag, has merged.

## Amendment 2026-12-04: the updater pins the commit of the release tag and refs/heads/main (#223)

The updater accepted an archive attested by `package-release.yml` from any commit and any ref, so another validly attested build of this repository (for example an older release) could stand in for the release the tray offered. The first-install script already pins the commit of the requested tag. The updater now resolves the commit of the release tag it was asked to install through the GitHub REST API (lightweight and annotated tags, with the same rules as `scripts/install.ps1`) and refuses the update if it cannot. Both `gh attestation verify` runs, with the pinned trusted root and the live-root retry, add `--source-digest <that commit>` and `--source-ref refs/heads/main`. A `refs/tags/<tag>` pin is still not used, because stable releases are built by the push to `main` that release-please tags. Because each update is verified by the updater already installed, the pin applies from the update after the release that ships it. Preview builds are out of scope.
