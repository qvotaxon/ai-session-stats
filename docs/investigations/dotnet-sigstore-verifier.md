# Investigation: can a .NET Sigstore verifier or cosign replace `gh` for release provenance checks?

- Status: Complete
- Date: 2026-11-29
- Issue: qvotaxon/ai-session-stats#140
- Depends on: qvotaxon/ai-session-stats#100 (merged as #139; release v1.5.0 carries a real attestation bundle)
- Scope: read-only investigation. No product code changes, no new dependency, no package or binary added to the repository.

## Goal

The tray updater verifies release build provenance by shelling out to the
GitHub CLI (`gh attestation verify`). That depends on `gh` being installed and,
without a published bundle, authenticated; when `gh` is unavailable the updater
falls back to the SHA-256 check with a visible warning
(`scripts/update-release.ps1`, `Test-ReleaseProvenance`). This investigation
decides whether a .NET Sigstore verifier library or `cosign` achieves the exact
same goal as `gh attestation verify`, and whether either is smaller or simpler
to ship and maintain than bundling `gh` in the installer only.

The verdict for each option is one of: **same goal achieved**, **partly**, or
**not**.

## What the current check actually verifies

`gh attestation verify <file> --repo qvotaxon/ai-session-stats [--bundle <bundle>]`
(`scripts/update-release.ps1:283-288`) checks, against a GitHub Artifact
Attestation bundle produced by `actions/attest-build-provenance`
(`.github/workflows/package-release.yml`, `attest-archive` /`attest-installer`):

1. the DSSE signature over the in-toto SLSA provenance statement;
2. the signing certificate chains to the Sigstore trusted root (Fulcio);
3. transparency-log inclusion (Rekor), with the log entry's inclusion proof and
   a signed checkpoint, plus the embedded signed timestamp;
4. the subject digest in the statement equals the SHA-256 of the file;
5. the certificate identity: the repository (`--repo`) and, optionally, the
   signer workflow (`--signer-workflow` / `--cert-identity`). The current call
   passes `--repo` only, so the workflow path is **not** pinned today.

## Environment and artifacts tested

| Thing | Value | How verified |
| --- | --- | --- |
| Release under test | `v1.5.0` (stable, not a preview) | GitHub Releases API; attested by #139. |
| Archive | `SessionInsights-win-x64.zip`, 51 295 810 bytes | Downloaded from the release; SHA-256 `b2fa4a…c540` matches the published `.sha256`. |
| Bundle | `SessionInsights-win-x64.zip.sigstore.json`, 11 135 bytes, `mediaType` `application/vnd.dev.sigstore.bundle.v0.3+json` | Downloaded from the release. |
| `gh` | 2.105.0 | `gh --version` on the agent host. |
| OpenSSL | 3.5.5 | `openssl version`. |
| .NET SDK | 11.0.100 | `dotnet --version` (present, used for no product change). |
| Network | Restricted: the GitHub REST API host and the Sigstore TUF mirrors are blocked by a DNS proxy; `github.com` release downloads succeed. | `curl` probes (403 / `Could not resolve host`). |

> The restricted network is a property of this agent sandbox, not of an end
> user's machine. It is, however, a faithful stand-in for the **offline / stale
> TUF** case the acceptance criteria ask about, and it is why the `gh` runs
> below could not complete here. Re-run on a networked machine to see the
> positive `gh` result.

## Hands-on results

### Bundle anatomy (what each verifier must check)

Decoding the real bundle (`python3`, `openssl`):

- **DSSE envelope**: `payloadType` `application/vnd.in-toto+json`,
  `predicateType` `https://slsa.dev/provenance/v1`, `buildType`
  `https://actions.github.io/buildtypes/workflow/v1`.
- **Subject**: name `SessionInsights-win-x64.zip`, digest
  `sha256:b2fa4ac4b899103d1e61e8396f8490836db672593130a77a12fa328d8fe3c540` —
  **equal to the published archive SHA-256**.
- **Leaf certificate**: issuer `O=sigstore.dev, CN=sigstore-intermediate`; SAN
  URI
  `https://github.com/qvotaxon/ai-session-stats/.github/workflows/package-release.yml@refs/heads/main`;
  the GitHub Fulcio OID extensions `1.3.6.1.4.1.57264.1.*` carrying the
  repository, workflow, ref and run identity.
- **Transparency log**: one Rekor `tlogEntry` (log index 4165196325,
  integratedTime 1795891888) with an inclusion proof, plus
  `timestampVerificationData`.

So the bundle contains everything the five checks above need.

### Signature check (independent of any verifier tool)

Reconstructing the DSSE PAE and verifying with the leaf certificate's public key
(ECDSA P-256 / SHA-256):

- Real envelope → `openssl dgst -sha256 -verify` → **`Verified OK`**.
- One byte appended to the PAE → **`Verification failure`**.

This is the exact signature step cosign and a .NET Sigstore library perform; it
passes on the genuine statement and fails on a tampered one.

### Subject-digest check (tamper and wrong-file)

- Genuine archive SHA-256 `b2fa4a…c540` = bundle subject digest. **Match.**
- Archive with six bytes appended → SHA-256
  `82262c370116141043f81c705a1823aedc132bc1e743d1b6472ad2bd3606d094`
  ≠ bundle subject digest. **Mismatch** — any conformant verifier (`gh`,
  `cosign`, a .NET library) rejects it at this step.

### `gh attestation verify`, offline, in this sandbox

```
gh attestation verify SessionInsights-win-x64.zip \
  --repo qvotaxon/ai-session-stats --bundle SessionInsights-win-x64.zip.sigstore.json
→ error creating Sigstore verifier: no valid Sigstore verifiers could be initialized  (exit 1)
```

The cache (`~/.cache/gh/.sigstore/root/`) held only the TUF trust-anchor
`root.json` for both the GitHub mirror and the public-good CDN; the GitHub
anchor was **version 3, expired 2025-04-11**, and the `targets/` directories and
the `timestamp`/`snapshot`/`targets` metadata were **absent**. `gh` therefore
has to fetch fresh TUF metadata to assemble the trusted root, and with the
mirror blocked it cannot, so it fails **before** reaching the signature,
digest, or identity checks. `gh` exposes `--custom-trusted-root <trusted_root.jsonl>`
"likely for offline verification", which bypasses the TUF fetch when a valid
trusted root is supplied out of band (a stray Homebrew `trusted_root.json` on
the host failed to parse — wrong shape — so this path was not completed here).

**This is the central offline finding and it applies to every candidate**: the
hard part of offline provenance verification is not the crypto, it is obtaining
and trusting the Sigstore **trusted root** (Fulcio roots, Rekor keys, timestamp
authority) via TUF, which is a network operation unless the full, unexpired TUF
metadata is already on disk or a trusted root is pinned into the app.

## Option comparison

### Checks covered

| Check | `gh attestation verify` | `cosign verify-blob-attestation` | .NET Sigstore library (`Sigstore` NuGet) |
| --- | --- | --- | --- |
| DSSE signature | yes | yes | yes |
| Cert chain to Fulcio root | yes | yes | yes |
| Rekor inclusion + checkpoint | yes | yes | yes (via trusted root) |
| Subject digest = file SHA-256 | yes (built in) | yes (`--check-claims` / digest input) | yes |
| Repository identity | yes (`--repo`) | yes (`--certificate-identity[-regexp]` on the SAN) | yes (expected SAN / issuer policy) |
| Workflow identity | yes (`--signer-workflow`) | yes (SAN regexp) | yes (SAN policy) |
| GitHub-specific convenience (resolve `--repo` → SAN, API fetch of attestations) | yes | no — you supply SAN and issuer yourself | no — you supply the policy yourself |

No candidate is missing a **cryptographic** check. The difference is ergonomics:
`gh` knows the GitHub attestation conventions (it turns `--repo` into the SAN
pattern and can fetch the bundle from GitHub's API); `cosign` and the .NET
library need the caller to spell out the certificate-identity and OIDC-issuer
policy explicitly. For the updater's goal (offline `--bundle` with the identity
pinned) that explicitness is acceptable and arguably safer.

### Trusted root (TUF), offline and stale

| | `gh` | `cosign` | .NET Sigstore library |
| --- | --- | --- | --- |
| Default root source | TUF (GitHub mirror + public-good), cached under `~/.cache/gh` | TUF (`tuf-repo-cdn.sigstore.dev`), cached under `~/.sigstore` | TUF via Sigstore's updater, or an app-supplied trusted root |
| Offline with fresh cache | works | works | works |
| Offline with no/stale cache | **fails at verifier init** (shown above) | fails to refresh TUF | fails unless a trusted root is supplied |
| Pin a trusted root to avoid the network | `--custom-trusted-root` | `--trusted-root` | pass a `TrustedRoot` to the verifier |

For an updater that must verify **before** installing, on a machine that may be
offline, the only robust design — with any tool — is to **pin a trusted root**
in the app and verify against the published `--bundle`, refreshing the pinned
root through the app's own (already attested) update stream. None of the three
is magically better here; the .NET library and `cosign` simply make the pin a
first-class input, whereas `gh` hides it behind an "advanced" flag.

### Maintenance, provenance, size, licence, host fit

| | `gh` (bundled in installer only, pinned by SHA-256) | `cosign` (bundled binary) | .NET Sigstore library (NuGet) |
| --- | --- | --- | --- |
| Publisher | GitHub (`cli/cli`) | Sigstore project (`sigstore/cosign`), a CNCF/OpenSSF project | `sigstore/sigstore-dotnet`, **early / pre-1.0** |
| Pin & verify by hash | yes (release asset SHA-256; itself attested) | yes (checksums + its own attestation) | NuGet package hash / lockfile; transitive deps too |
| Approx. size added | ~40–50 MB | ~30–45 MB (single Go binary) | a few MB of managed DLLs, but pulls transitive deps |
| Runs in Windows PowerShell 5.1 host | separate process (as today) | separate process | **in-process** possible, but the tray/updater targets the .NET Framework behind PowerShell 5.1; the maintained `Sigstore` package targets modern .NET, so it would need a **separate .NET process or a helper exe**, not a 5.1 in-proc call |
| Licence | MIT | Apache-2.0 | Apache-2.0 |
| Added dependency to the app | no (external process) | no (external process) | **yes** — exactly what this issue forbids, and #140's acceptance criteria say "no new dependency is added to the app" |
| Where it can live safely | installer-placed, outside the update archive | installer-placed, outside the update archive | shipped inside the app → **would be replaced by a tampered update archive**, defeating the purpose, unless placed outside the archive like the others |

### Where the verifier must live

A verifier that ships **inside** the update archive is worthless: a tampered
archive would carry its own obliging verifier. Any option — `gh`, `cosign`, or a
.NET helper — must live **outside** the archive being verified: installer-placed
next to the app, updated only by the installer, never by the self-update swap.
This constraint is identical for all three and does not distinguish them.

## Verdicts

- **`cosign verify-blob-attestation`** — *same goal achieved* (technically). It
  performs every cryptographic and identity check `gh` does, offline against
  `--bundle` with `--trusted-root` pinned. It is a separate process like `gh`,
  Apache-2.0, from a trustworthy source, pinnable by hash. It is **not smaller
  or simpler** than bundling `gh`: similar size, another third-party binary to
  own and bump, and it loses `gh`'s GitHub-aware ergonomics (you must hand-write
  the SAN/issuer policy).
- **.NET Sigstore library** — *partly*. The maintained `Sigstore` NuGet can do
  the checks in principle, but (a) it is early / pre-1.0, (b) it targets modern
  .NET, not the .NET Framework behind the tray's Windows PowerShell 5.1 host, so
  it needs a **separate .NET process or helper exe anyway** — removing the
  in-process advantage that was its main appeal — and (c) using it **adds a
  dependency to the app**, which #140 explicitly rules out. Not recommended now.
- **Bundle `gh` in the installer only, pinned by SHA-256** — the simplest way to
  make verification *always available*: one pinned binary, MIT, placed outside
  the update archive, with the richest GitHub-aware verification and the smallest
  change to today's code path (the updater already calls `gh`). Cost: ~40–50 MB
  and owning the version bump.
- **Keep `gh` as today (no bundle)** — correct and already shipped. Verification
  is "best-effort": available when `gh` is installed (offline via `--bundle`
  needs the TUF cache fresh or a pinned root), otherwise it falls back to the
  SHA-256 check with a visible warning, and a genuine verification failure is
  always fatal.

## Recommendation

**Do not adopt `cosign` or the .NET Sigstore library.** Neither is smaller or
simpler than bundling `gh`, the .NET library would add a forbidden app
dependency and still need a separate process on the 5.1 host, and `cosign` only
matches `gh` while being another binary to own without `gh`'s GitHub-aware
ergonomics.

For *availability*, the real choice is between **keeping `gh` as-is** and
**bundling `gh` in the installer only, pinned by SHA-256, placed outside the
update archive**. Bundling is the better availability/complexity trade and
leaves the code path almost unchanged; it costs ~40–50 MB and a version bump to
own. This is a decision for the owner, not for this read-only investigation.

Independently of which binary is used, the **offline weakness is the trusted
root, not the crypto**: the updater's offline `--bundle` call still needs fresh
TUF metadata unless a trusted root is pinned. A worthwhile follow-up — for any
option — is to pin a Sigstore trusted root alongside the app and pass it
(`--custom-trusted-root` for `gh`, `--trusted-root` for `cosign`) so offline
verification is deterministic, and to add `--signer-workflow` so the workflow
path is pinned, not just the repository.

### Suggested follow-up issues (for the owner to file/accept)

1. If bundling `gh`: an implementation issue to place a SHA-256-pinned `gh` in
   the installer outside the update archive and point the updater at it.
2. Pin a Sigstore trusted root next to the app and use `--custom-trusted-root`
   (or the chosen tool's equivalent) for deterministic offline verification;
   refresh it through the attested update stream.
3. Tighten identity: add `--signer-workflow`/`--cert-identity` so the signing
   workflow path is enforced, not only `--repo`.

## Reproduction (networked machine)

```sh
tag=v1.5.0
base="https://github.com/qvotaxon/ai-session-stats/releases/download/$tag"
curl -sSLO "$base/SessionInsights-win-x64.zip"
curl -sSLO "$base/SessionInsights-win-x64.zip.sha256"
curl -sSLO "$base/SessionInsights-win-x64.zip.sigstore.json"
sha256sum -c SessionInsights-win-x64.zip.sha256

# gh (needs TUF reachable, or --custom-trusted-root for offline):
gh attestation verify SessionInsights-win-x64.zip \
  --repo qvotaxon/ai-session-stats \
  --bundle SessionInsights-win-x64.zip.sigstore.json

# Tamper → subject-digest mismatch, must fail:
cp SessionInsights-win-x64.zip tampered.zip && printf tamper >> tampered.zip
gh attestation verify tampered.zip \
  --repo qvotaxon/ai-session-stats \
  --bundle SessionInsights-win-x64.zip.sigstore.json   # expect failure

# Wrong repo → identity mismatch, must fail:
gh attestation verify SessionInsights-win-x64.zip \
  --repo some-other/repo \
  --bundle SessionInsights-win-x64.zip.sigstore.json   # expect failure
```
