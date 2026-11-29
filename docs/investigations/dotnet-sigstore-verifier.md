# Investigation: can a .NET Sigstore verifier or cosign replace `gh` for release provenance checks?

- Status: Complete
- Date: 2026-11-29
- Issue: qvotaxon/ai-session-stats#140
- Depends on: qvotaxon/ai-session-stats#100 (merged as #139). Builds on #141 (merged as #144), which pinned the signer workflow.
- Scope: read-only investigation. No product code changes, no new dependency, no package or binary added to the repository.

## Goal

The tray updater verifies release build provenance by shelling out to the GitHub CLI (`gh attestation verify`). That depends on `gh` being installed and, without a published bundle, authenticated. When `gh` is unavailable the updater falls back to the SHA-256 check with a visible warning (`scripts/update-release.ps1`, `Test-ReleaseProvenance`, issue #100). This investigation decides whether a .NET Sigstore verifier library or `cosign` achieves the exact same goal as `gh attestation verify`, and whether either is smaller or simpler to ship and maintain than bundling `gh` in the installer only.

The verdict for each option is one of: **same goal achieved**, **partly**, or **not**.

## What the current check verifies

`gh attestation verify <archive> --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners [--bundle <bundle>]` (`Test-ReleaseProvenance`, since #144) checks, against a GitHub Artifact Attestation bundle made by `actions/attest-build-provenance`:

1. the DSSE signature over the in-toto SLSA provenance statement;
2. the signing certificate chains to the Sigstore trusted root (Fulcio);
3. transparency-log inclusion (Rekor);
4. the subject digest in the statement equals the SHA-256 of the file;
5. the certificate identity: the repository, the signer workflow and a GitHub-hosted runner.

## Method and artifacts

Everything below was **run**, not inferred, unless it is marked *docs only* or *inferred*. Two experiments ran in an isolated scratch directory each, against the real release.

| Thing | Value |
| --- | --- |
| Release under test | `v1.5.0` (stable), archive `SessionInsights-win-x64.zip` (51 295 810 bytes) and its bundle `SessionInsights-win-x64.zip.sigstore.json` (Sigstore bundle v0.3) |
| Certificate | SAN and build signer `.../.github/workflows/package-release.yml@refs/heads/main`, issuer `https://token.actions.githubusercontent.com`, source ref `refs/heads/main`, GitHub-hosted runner. The called workflow is the signer; `release.yml` is the caller. |
| Negative inputs | the archive with one byte appended (tampered); a wrong signer (`release.yml`); a wrong repository; a wrong issuer |
| `gh` | 2.103.3 |
| `cosign` | v3.1.6, Windows amd64 |
| .NET libraries | `Sigstore` 1.1.1 and `Sigstore.Net` 1.0.3 (see below), .NET SDK 11 |
| Offline simulation | the process proxy variables pointed at a closed local port and an empty cache directory, so nothing could reach the network |

An earlier draft of this document was written in a sandbox that blocked the Sigstore TUF hosts, so it could not run any verifier. Its comparison tables came from general knowledge. This version replaces them with results.

## Results

### `gh attestation verify` (run)

| Case | Result |
| --- | --- |
| Real archive and bundle, `--repo` only | verifies |
| Same, with `--signer-workflow .../package-release.yml --deny-self-hosted-runners` | verifies |
| `--signer-workflow .../release.yml` | fails |
| Wrong repository | fails |
| Tampered archive | fails |
| `--source-ref refs/tags/v1.5.0` | fails: `expected SourceRepositoryRef to be refs/tags/v1.5.0, got refs/heads/main` |
| `--source-ref refs/heads/main` | verifies |
| Unauthenticated, with the bundle | verifies (no login needed) |
| Unauthenticated, no bundle | exit code 4 and the login prompt |

**The trusted root is the hard part, for every tool.** `gh attestation verify --bundle` still fetches the Sigstore trusted root over TUF at start-up. With the TUF hosts unreachable and an empty cache it fails with `no valid Sigstore verifiers could be initialized` before it checks anything. `gh attestation trusted-root` prints the roots, and passing that file with `--custom-trusted-root` makes the same command verify the real bundle with no network and an empty cache. Tampered, wrong-repository and wrong-signer cases still fail with the pinned root.

`gh attestation trusted-root` prints two roots, one per line. The same file works as a whole for `gh`; for the other tools below only the first line (the public-good Sigstore root) verifies this bundle, because the repository is public and its signatures are in the public-good Fulcio and Rekor.

### `cosign verify-blob-attestation` (run)

`cosign` v3.1.6 verifies the bundle with:

```
cosign verify-blob-attestation --bundle <bundle> --type slsaprovenance1 \
  --trusted-root <public-good root> \
  --certificate-identity https://github.com/qvotaxon/ai-session-stats/.github/workflows/package-release.yml@refs/heads/main \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com <archive>
```

| Case | Result |
| --- | --- |
| Real archive | `Verified OK` |
| Tampered archive | fails: `provided artifact digests do not match digests in statement` |
| Identity ending `release.yml` | fails: no matching certificate identity |
| Wrong repository in the identity | fails |
| Wrong issuer | fails |
| Default `--type` (not `slsaprovenance1`) | fails: `invalid predicate type` |
| Offline, `--trusted-root` supplied | `Verified OK` |
| Offline, no `--trusted-root` | fails: it fetches the root over TUF at run time |
| The wrong root line (the GitHub-instance one) | fails: `not enough verified log entries from transparency log` |

The binary is **193 MB** (192 786 944 bytes, SHA-256 matches the release's checksum file; that checksum file's own signature was not verified, and the binary has no GitHub attestation, only `.sigstore.json` bundles).

### .NET Sigstore libraries (run)

There is no `sigstore/sigstore-dotnet` repository. Two maintained NuGet libraries exist, both from individual maintainers:

| | `Sigstore` (mitchdenny/sigstore-dotnet) | `Sigstore.Net` (ozimakov/sigstore-dotnet) |
| --- | --- | --- |
| Latest stable | 1.1.1 (2026-10-09) | 1.0.3 (2026-05-02) |
| Target frameworks | net10.0 only | net8.0, net9.0, net10.0 |
| Licence | MIT | Apache-2.0 |
| Dependencies | `Tuf`, BouncyCastle | BouncyCastle, Protobuf, several Microsoft.Extensions packages, System.Security.Cryptography.Pkcs |
| Output size | about 5.6 MB | about 6.9 MB (much of it runtime packages a self-contained app already carries) |
| Stars / open issues | 8 / 9 | 1 / 0 |

Both verify the real bundle, online with TUF and offline with a supplied trusted root, and both reject a wrong issuer. **Neither enforces everything `gh` does by default; the caller has to add checks:**

- `Sigstore` 1.1.1 pins the exact workflow identity, but **does not compare the file's SHA-256 with the statement's subject digest**: the tampered archive passed the library call and failed only after a manual digest comparison was added.
- `Sigstore.Net` 1.0.3 checks the subject digest, but its identity policy matches the certificate's OIDC subject extension, not the SAN. A GitHub certificate carries that extension, so an exact-SAN policy for the workflow **failed on the genuine release**, and a regex policy accepted the wrong workflow unless the caller compared the SAN itself.

Verified by running: DSSE signature, Fulcio chain to the trusted root, Rekor inclusion proof and signed entry timestamp (`Sigstore.Net` logs it), issuer pinning. *Docs only, not run:* signed certificate timestamps, checkpoint verification, timestamp-authority checks, `Sigstore.Net`'s conformance claim. Not tested: predicate-level policy and revocation.

**Runtime fit (inferred from the packages' lib folders, not run):** neither package ships netstandard2.0 or .NET Framework, so neither loads in-process from Windows PowerShell 5.1. Using one means a separate .NET 8 (or .NET 10) process or a self-contained helper executable (its size untested).

## Option comparison

| | `gh` (as shipped) | `gh` bundled in the installer | `cosign` | .NET library |
| --- | --- | --- | --- | --- |
| Same checks as `gh` | n/a | n/a | yes, with a hand-written identity, issuer, predicate type and root | partly; the caller must add checks, and a mistake fails open |
| Policy to maintain | `--repo` plus two flags | same | full identity string, issuer, type, root | custom code for identity and digest |
| Size | none | 42 MB `gh.exe` (15 MB zipped) | 193 MB | about 6 MB plus a helper process or runtime |
| Always available | no | yes | yes (if bundled) | yes (if bundled) |
| Runs from Windows PowerShell 5.1 | separate process | separate process | separate process | separate .NET process or helper exe |
| Trusted root | TUF, or `--custom-trusted-root` | same | TUF, or `--trusted-root` | TUF, or a supplied root |
| Maintainer and maturity | GitHub | GitHub | Sigstore project | single maintainers, low usage |
| Licence | MIT | MIT | Apache-2.0 | MIT / Apache-2.0 |

**Where the verifier must live.** A verifier inside the update archive is worthless, because a tampered archive would carry its own obliging verifier. Any option must be installer-placed, pinned by hash, and replaced only by the installer, never by the self-update swap. This is identical for every option.

## Verdicts

- **`cosign verify-blob-attestation`: same goal achieved.** It makes every check `gh` makes that was observable, including offline with a pinned root, and negative cases all fail. It is not smaller or simpler: it is four times the size of `gh`, needs the whole identity, issuer, type and root written by hand, and has no `--repo` shortcut.
- **.NET Sigstore library: partly.** It verifies the bundle and runs offline with a pinned root, but each library left a security-critical check (subject digest, or workflow identity) to the caller, so the first working integration can fail open. Both need a separate modern .NET process on the 5.1 host. Both are single-maintainer projects.
- **`gh` bundled in the installer (outside the update archive, SHA-256 pinned): same goal achieved, and the simplest way to make verification always available.** The updater already calls `gh`; the code path barely changes. Cost: 42 MB on disk (15 MB download) and owning `gh` version bumps.
- **Keep `gh` as shipped: same goal achieved when `gh` is present.** Otherwise the updater falls back to the SHA-256 check with a warning.

## Recommendation

1. **Do not adopt `cosign` or a .NET Sigstore library.** Neither is smaller or simpler than `gh`, and the libraries move security checks into custom code.
2. **Keep `gh` and decide whether to bundle it.** Bundling makes verification always available and is the only way to later fail closed. That is a decision for the owner, not for this read-only investigation.
3. **Fix the updater's offline weakness regardless of binary.** The updater treats any failed `gh` run with a bundle as a failed verification. With the Sigstore TUF hosts unreachable but `github.com` reachable, a genuine release aborts with "failed build provenance verification" although nothing was tampered with. This was reproduced with the real updater function. Pinning a trusted root next to the app and passing `--custom-trusted-root` removes the network dependency, but a pinned root can go stale when Sigstore rotates it, so it needs a refresh path.

### Suggested follow-up issues (for the owner to file or accept)

1. Pin a Sigstore trusted root and make verification deterministic offline, with a way to refresh it, and report a verifier that cannot start differently from a failed verification.
2. If bundling `gh`: place a SHA-256-pinned `gh` in the installer outside the update archive and point the updater at it.
3. After a verifier is guaranteed present: make verification mandatory (fail closed) instead of falling back to the checksum.

The signer-workflow pinning suggested by the first draft of this investigation is already done (#141).

## Reproduction (networked machine)

```sh
tag=v1.5.0
base="https://github.com/qvotaxon/ai-session-stats/releases/download/$tag"
curl -sSLO "$base/SessionInsights-win-x64.zip"
curl -sSLO "$base/SessionInsights-win-x64.zip.sha256"
curl -sSLO "$base/SessionInsights-win-x64.zip.sigstore.json"
sha256sum -c SessionInsights-win-x64.zip.sha256
signer=qvotaxon/ai-session-stats/.github/workflows/package-release.yml

# gh, as the updater calls it:
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats \
  --signer-workflow "$signer" --deny-self-hosted-runners \
  --bundle SessionInsights-win-x64.zip.sigstore.json

# gh with a pinned trusted root (works with no network and an empty cache):
gh attestation trusted-root > trusted_root.jsonl
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats \
  --bundle SessionInsights-win-x64.zip.sigstore.json --custom-trusted-root trusted_root.jsonl

# Tamper, wrong repository and wrong signer must each fail:
cp SessionInsights-win-x64.zip tampered.zip && printf x >> tampered.zip
gh attestation verify tampered.zip --repo qvotaxon/ai-session-stats --bundle SessionInsights-win-x64.zip.sigstore.json
gh attestation verify SessionInsights-win-x64.zip --repo some-other/repo --bundle SessionInsights-win-x64.zip.sigstore.json
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats \
  --signer-workflow qvotaxon/ai-session-stats/.github/workflows/release.yml \
  --bundle SessionInsights-win-x64.zip.sigstore.json

# cosign (first line of trusted_root.jsonl saved as root.json):
head -n1 trusted_root.jsonl > root.json
cosign verify-blob-attestation --bundle SessionInsights-win-x64.zip.sigstore.json \
  --type slsaprovenance1 --trusted-root root.json \
  --certificate-identity "https://github.com/$signer@refs/heads/main" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com SessionInsights-win-x64.zip
```
