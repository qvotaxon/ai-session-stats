# ADR-0014 – Ship a pinned GitHub CLI and Sigstore trusted root as the updater's provenance verifier

## Status

Accepted (2026-11-29)

## Prologue (Summary)

In the context of the tray updater verifying the build provenance of each release it installs, facing a verifier that exists only when the user happens to have the GitHub CLI installed, we decided for installing a pinned `gh` and a pinned Sigstore trusted root next to the app, outside the folder the updater swaps, and refreshing them only from archives that have already been verified, to achieve a verifier that is always present and needs no network, accepting about 42 MB on disk, a 15 MB larger download for each update, and the burden of bumping `gh` ourselves.

## Discussion (Context)

The updater verifies each downloaded archive with `gh attestation verify` (#100). Without a working `gh` it falls back to the SHA-256 checksum with a warning, so an attacker who replaces the release zip and removes the bundle asset passes for those users. The investigation in `docs/investigations/dotnet-sigstore-verifier.md` (#140) compared the options against the real 1.5.0 release.

- Constraint: a verifier inside the archive being verified is worthless, because a tampered archive would bring its own verifier (and its own trusted root). It must be installed by the installer, pinned by hash, and replaced only by something already verified.
- Constraint: `gh attestation verify` loads the Sigstore trusted root over TUF before it examines the archive, even with `--bundle`; with the TUF hosts unreachable it cannot start (#145). A pinned root removes that network dependency.
- Rejected, `cosign`: the same checks with a hand-written policy, but 193 MB, no runner-environment check, and a repository check only when an extra flag is remembered.
- Rejected, a .NET Sigstore library: each tested library left a security-critical check (subject digest, or workflow identity) to the caller, so a first integration can fail open, and both target modern .NET only, so they would need a separate process from the Windows PowerShell 5.1 host.
- Rejected, keeping `gh` as an optional dependency: the check would stay effectively optional for users without `gh`, and fail-closed verification (#147) could never be switched on.
- Non-goals: first-install verification (#101) and making verification mandatory (#147).

## Solution (Decision)

- The release build downloads one pinned `gh` for Windows, checks its SHA-256 against `scripts/tools/gh-pin.json` (the single place that records the version and hash), and fetches the Sigstore trusted root with `gh attestation trusted-root`. These go in a `tools` folder in the release archive, with the `gh` licence and `THIRD-PARTY-NOTICES.md`.
- Setup installs `tools` to `%LOCALAPPDATA%\SessionInsights\tools`, outside the `app` folder that the updater swaps.
- The updater runs the installed `gh` by absolute path in preference to any `gh` on `PATH`, with `--custom-trusted-root` pointing at the pinned root. If the pinned root rejects a bundle (it can go stale when Sigstore rotates), the updater retries once against the live root; a tampered download fails both.
- After an archive has been verified and the new version is healthy, the updater replaces the installed `tools` with the archive's. An archive accepted on its checksum alone never replaces an installed verifier, and an archive's `gh` is never used to verify that same archive. An install that predates the tools has no verifier, so its first update is accepted on its checksum, as today. The older updater already on that machine runs the new `install-task.ps1` from the archive, which installs the tools when none exist, so every later update whose release publishes its bundle is verified.
- The `gh` pin is bumped by hand (see `CONTRIBUTING.md`). We do not add `gh` or the trusted root to the repository, and we do not change the fallback when no verifier is available; that is #147.

## Consequences (Results)

- Positive: a published bundle is verified on every install that has the tools, without a login or network access; an install that predates them gets them with its next update.
- Positive: the verifier cannot be replaced by the archive it checks.
- Negative: about 42 MB more on disk, and about 15 MB more to download for every update, because the tools travel in each archive so that existing installs receive them.
- Negative: `gh` becomes ours to bump, and a stale pinned root costs a network round trip until the next verified update refreshes it.
- Negative: the first update of an install that predates the tools is not verified.
- Negative: a release that publishes no bundle is still accepted on its checksum with a warning until verification becomes mandatory (#147), so the bundled verifier does not by itself close that downgrade.
- Follow-up: #147 makes verification mandatory once the tools are on installed machines (trigger: this ADR accepted and released).
- Follow-up: #101 covers verifying a first install, which this decision does not.

## Amendment 2026-11-29: provenance verification is now mandatory (#147)

The consequence that a release publishing no bundle is still accepted on its checksum with a warning, until verification becomes mandatory, no longer holds. The updater now never accepts an archive on its checksum alone: a missing verifier, a missing bundle, a verifier that does not respond or cannot start, and a failed verification all stop the update before anything is downloaded, extracted or installed. The verifier is the installed `gh` only, a `gh` on `PATH` is no longer used, and an install without the tools is told to run Setup again. Installs that predate the tools still receive them with their first update, which the older updater already on the machine accepts on its checksum.
