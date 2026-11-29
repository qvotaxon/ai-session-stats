# Investigation: provenance-verified first installs without a code-signing certificate

- Status: Complete
- Date: 2026-11-29
- Issue: qvotaxon/ai-session-stats#101
- Depends on: #100 (attestations, merged as #139), #140 (verifier comparison, merged as #143), #146 (bundled verifier, merged as #150), #145 (merged as #148)
- Scope: read-only investigation. No product code changes, no new dependency, no package or binary added to the repository.

## Goal

Updates are covered: the tray verifies each stable archive with a pinned `gh` and a pinned Sigstore trusted root that Setup installs outside the updater's folder (ADR-0014, #146), and #147 will make that verification mandatory. A **first install** gets none of this. `SessionInsights-Setup.exe` cannot vouch for itself, so the first verification has to come from something the user already trusts. There is no Authenticode certificate. This investigation decides how a user can get a provenance-verified first install, or something comparably strong, without one.

## The problem in one paragraph

The installer is attested (provenance, signer `package-release.yml` on a GitHub-hosted runner), but nothing on the user's machine checks it. Anything inside the installer, including the bundled `gh`, is part of the thing being verified, so it cannot be the verifier (ADR-0014). The verifier, its pinned hash or its trust root must therefore arrive by another path: an install script served from the repository, a package manager's reviewed manifest, or the user running a documented command with their own `gh`.

## Method and evidence

Everything below was **run** against the real v1.5.0 release unless marked *docs only* (read from documentation, not reproduced) or *inferred*. The installer was downloaded into an empty scratch directory (treated as untrusted data) and checked with `gh` 2.106.0 and the pinned trusted root from #146. The "offline" runs set the proxy variables to a closed local port and used empty cache and `gh` config directories, so neither the network nor a login was available.

### What the release publishes

`gh release view v1.5.0` lists `SessionInsights-Setup.exe`, its `.sha256`, the zip, its `.sha256`, `SessionInsights-win-x64.zip.sigstore.json` and the SBOM. The `attest-installer` job attests `SessionInsights-Setup.exe`, but no `.sigstore.json` is published for it; only the zip has one. The installer's attestation therefore lives only in GitHub's attestations store.

### Verifying the real installer

| Check | Result |
| --- | --- |
| `gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow .../package-release.yml --deny-self-hosted-runners`, logged in | verifies |
| The same command, no login and no token | fails: exit code 4 and the `gh auth login` prompt |
| `GET /repos/qvotaxon/ai-session-stats/attestations/sha256:<installer digest>` with `curl`, no token | HTTP 200 with one attestation (the whole bundle). The unauthenticated limit is 60 requests per hour per address |
| `gh attestation download` (logged in) | writes the bundle as `sha256-<digest>.jsonl` |
| Installer + that bundle, pinned trusted root, no network, no login, signer and runner flags | verifies |
| Tampered installer (one byte appended) | fails |
| Wrong signer (`release.yml`) | fails |
| Wrong repository | fails |
| The release zip checked against the installer's bundle | fails (the attestation binds to one digest) |

The installer's certificate identity is the same as the zip's: `package-release.yml@refs/heads/main`, a GitHub-hosted runner, source ref `refs/heads/main`.

So the cryptographic check works offline and unauthenticated **once a bundle file is in hand**. Only the online lookup (`gh attestation verify` with no `--bundle`) needs a login.

### Two pitfalls found while building the prototype

- **Re-encoding the bundle breaks it.** The REST response nests the bundle. Writing it back out through code that mishandled UTF-8 produced a file that failed verification; with UTF-8 handled correctly every serialisation (default, compact, indented) verified. The bundle contains a transparency-log checkpoint whose signature line includes a non-ASCII dash that the verifier's parser needs, so the text must survive byte for byte. Anything that extracts the bundle from the REST response must read and write UTF-8 exactly (a naive default code page is the risk; the API itself returns `application/json; charset=utf-8`). A published `.sigstore.json` release asset avoids the problem, because it is copied as bytes.
- **`bundle_url` is not a plain file.** The `bundle_url` in the REST response returns a compressed blob, not the JSON, so it cannot be fed to `gh` as is.

### Mark of the Web

A file written by `Invoke-WebRequest` carries no `Zone.Identifier` stream, in both PowerShell 7 and Windows PowerShell 5.1 (checked on a downloaded asset). Browsers do add it. SmartScreen's reputation prompt keys off that mark (*docs only*), so, by inference (not tested), a `Setup.exe` fetched by a script would not trigger the prompt a browser download of the unsigned installer would. `winget` is different: its release notes describe marking the download as Internet zone, checking the SHA-256 and only then deciding whether to lower the mark (*docs only*). SmartScreen and Smart App Control behaviour for an unsigned, low-reputation installer was **not** tested here.

### Releases are not immutable

`GET /repos/qvotaxon/ai-session-stats/immutable-releases` reports `enabled: false`, and `gh release verify v1.5.0` finds no release attestation. A mutable release lets anyone with release write access replace an asset after publication (*docs only* for the general behaviour: once a release is published as immutable its assets cannot be added, modified or deleted, and it gets a signed release attestation that `gh release verify-asset` checks). The publish job also uses `gh release upload --clobber`, and previews are rebuilt in place, so turning immutability on needs care (see option 9).

## Threat model

What an attestation proves: this exact file was built from this repository by this workflow on a GitHub-hosted runner, at the commit recorded in the certificate. What it does not prove: that the code is benign, that the repository, its workflows or the maintainers' accounts were not compromised, or, by itself, which release or version the file is (the attested subject is the file name and its digest). A check that should answer "is this the file for release X" therefore has to tie the verified build to that release, for example by pinning the release's source commit.

| Attacker | Can they get a tampered installer accepted by a verified first install? |
| --- | --- |
| Replaces `Setup.exe` (and its `.sha256`) on the release only, for example with a stolen release-asset token | **No**, if the user's verification is anchored outside the release: the replacement has no valid attestation for the repository's workflow. A checksum alone does not stop this, because the checksum sits beside the file. |
| Replaces `Setup.exe` **and** the published bundle | **No.** A bundle is a signature by the workflow's short-lived identity; they cannot mint one for their binary without running the repository's workflow. They could attach someone else's attestation, which fails the repository and signer checks. A genuine attestation of a different build from this repository would pass those two checks, so the check also has to tie the file to the requested release (see the recommendation). |
| Network attacker without a trusted TLS certificate | **No.** Everything is fetched over TLS from `github.com`/`api.github.com`. |
| Can push to the default branch or run the release workflow | **Yes.** They would get a validly attested malicious build, and could edit any install script too. Nothing in this document defends against that; it is a repository-access control. |
| Edits the instructions the user follows (a README or website copy) | **Yes**, for a user who runs the altered command. The trust anchor is wherever the user got the command. |
| Compromises the user's machine or GitHub account first | **Yes**, out of scope. |

The consequence: an attestation check closes the "release assets swapped" class, **provided the check also ties the file to the requested release (see the recommendation), and the check and the trust root it uses do not come from the same release assets**.

## Options

| # | Option | Trust anchor | User friction | `gh` needed on the machine | Maintenance | Size | Verdict |
| - | ------ | ------------ | ------------- | -------------------------- | ----------- | ---- | ------- |
| 1 | `install.ps1` that verifies, then launches Setup | The script from the repository over TLS, plus a `gh` hash pinned in the script, plus Sigstore's trusted root via TUF | One command; no browser SmartScreen prompt, by inference, because the script writes the file | No: it downloads a hash-pinned `gh` to a temp folder | A pinned `gh` version and hash to bump (shared with #146's pin), one script | `gh` download of about 15 MB, deleted afterwards | **Recommended** |
| 2 | winget manifest | Microsoft's reviewed `winget-pkgs` repository and the manifest's pinned SHA-256 | Lowest: `winget install` | No | A pull request per release, a bot token | None | Good later, not an attestation check; see below |
| 3 | Documented manual `gh attestation verify` | The user's own `gh` | Highest; most users will skip it | Yes, and a login for the online form | None; already in the README | None | Keep as the fallback |
| 4 | Pinned `gh.exe` inside the app | None for the first install: it is inside the unverified installer | n/a | n/a | Done in #146 | 42 MB on disk | Does not help the first install |
| 5 | `gh attestation verify` online | GitHub's attestations API | Needs `gh auth login` | Yes | None | None | Answered: needs a login; the bundle path avoids it |
| 6 | Offline Sigstore verification | A pinned trusted root | See #140 | A verifier | Root rotation (#140, #146) | See #140 | Covered by #140 and #146 |
| 7 | A stub installer that downloads and verifies the payload | The stub itself, which is unverified | Same as today | n/a | More code | Small stub | Adds nothing |
| 8 | Authenticode signing | A code-signing certificate | Lowest SmartScreen friction once reputation builds | No | Certificate cost and renewal | None | Recorded only |
| 9 | Immutable releases | GitHub, plus the release attestation | None for the user | Only for `gh release verify` | A repository setting, and care with the preview flow | None | Complementary; owner decision |

### Option 1: an install script (recommended)

The script runs on any Windows machine with Windows PowerShell 5.1 or later and does this:

1. Download a **specific `gh` Windows release** over TLS and check its SHA-256 against a constant in the script. The hash is the one pinned in `scripts/tools/gh-pin.json`, so there is one place to bump (#146).
2. Download the release's `SessionInsights-Setup.exe` and its attestation bundle. The cleanest source is a published `SessionInsights-Setup.exe.sigstore.json` release asset, which is copied as bytes; the unauthenticated REST route works but has the encoding pitfall above and the 60-requests-per-hour limit (a shared corporate address can hit it).
3. Run the temporary `gh attestation verify` with `--repo`, `--signer-workflow` and `--deny-self-hosted-runners`, and `--bundle`, and tie the file to the requested release: resolve the release tag's commit from the repository and pass it as `--source-digest`, with `--source-ref refs/heads/main` (checked offline with the pinned root against v1.5.0: the tag's commit passes, a different digest or ref fails). The trusted root comes from `gh`'s own TUF client (it needs `tuf-repo-cdn.sigstore.dev` and `tuf-repo.github.com`, which is acceptable for a first install on an online machine), or from a root pinned in the script.
4. Refuse to launch on any failure, delete the temporary files, then start Setup.

The trust anchor is the script as served by the repository over TLS, plus the pinned `gh` hash and Sigstore's root. That is stronger than today's "download and run" because a replaced installer no longer runs. It is **not** stronger against an attacker who can change the script, which is the repository-access class in the threat model. Two ways to run it matter:

- `irm <url> | iex` runs unreviewed remote code and bypasses file-based execution policy. A *download, read, run* form (`Invoke-WebRequest ... -OutFile install.ps1`, then `.\install.ps1`) costs the user one more step and lets them read it first. The README should lead with the download form.
- A script-downloaded `Setup.exe` has no Mark of the Web, so Windows does not show its browser-download SmartScreen prompt. That removes friction but also removes one signal. This is a policy choice for the owner; the script should say what it did.

Cost: a script of roughly 100 lines, a test that its pinned hash equals `gh-pin.json` (so a bump cannot leave it stale), and a workflow change to publish the installer bundle.

### Option 2: winget

*Docs only.* The `winget-pkgs` repository validates a submitted manifest automatically (schema, URL reachability, `InstallerSha256` against the downloaded file, static analysis and a SmartScreen check of the URL) and some submissions are reviewed by a moderator; a hash mismatch fails validation. `winget` re-checks the installer hash on the user's machine. Automating a submission per release is commonly done with `komac` through the `winget-releaser` action or `wingetcreate`; the action's documentation asks for a classic personal access token with the `public_repo` scope stored as a secret and a fork of `winget-pkgs` under the publishing account (fine-grained tokens were reported not to work for the pull request).

What it gives: a trust anchor the user already has (Microsoft's repository and client), the lowest friction, discoverability, and a pinned hash. What it does not give: the manifest's hash is whatever the submitter put there, so it is **not** a check of the attestation (a compromise before submission passes), and an unsigned installer may still meet SmartScreen or Smart App Control on Windows (*docs only*, unverified). The cost is a long-lived token and a manual approval path. It is worth doing after option 1 if the owner wants a package-manager install; it should not be the first-install control.

### Option 3: the manual step

`README.md` already documents `gh attestation verify` for the zip and the installer. It works, but it needs `gh`, a login for the online form, and a user who chooses to run it. Keep it as the fallback and add the `--bundle` form for the installer once the bundle is published.

### Option 4: the pinned `gh.exe` in the app

Setup now installs a pinned `gh` and trusted root (ADR-0014), but they are inside the installer being verified, so they cannot check it. They protect updates, not the first install.

### Options 5 and 6: authentication and offline verification

Already answered: the online form needs a login (confirmed again above for the installer), a bundle avoids it, and verification works offline with a pinned trusted root (#140, #146). The rotation burden is described there.

### Option 7: a stub installer

A small downloader that fetches and verifies a payload only moves the problem: the stub is an unverified executable the user runs first. It adds a second artifact and no trust anchor. Not recommended.

### Option 8: Authenticode and SmartScreen

*Recorded only.* A code-signing certificate (or a managed signing service) lets Windows show a publisher and, over time, builds reputation so SmartScreen stops warning. It proves who signed the file, not where it was built, and it costs money and renewal work. It would complement, not replace, the provenance check, and the owner has said none is available.

### Option 9: immutable releases

*Docs only* for the behaviour (see above). It would stop a post-publication asset swap on the release itself and adds a signed release attestation that `gh release verify` and `gh release verify-asset` can check, which is a second, independent check (the pinned `gh` was verified this way in #146). Turning it on is a repository setting. The release flow replaces assets in place for previews and uses `--clobber`, so the preview flow and the draft-then-publish ordering must be checked before enabling it. This is a decision for the owner, not a code change.

## Recommendation

1. **Publish the installer's attestation bundle** as `SessionInsights-Setup.exe.sigstore.json` beside the zip's, from the existing `attest-installer` output. Small workflow change; it makes offline and unauthenticated verification of the installer possible and avoids the REST route's pitfalls.
2. **Add `scripts/install.ps1`** that downloads a hash-pinned `gh`, verifies the installer against its bundle with the repository, signer and runner checks and ties it to the requested release (the release tag's commit as `--source-digest`, with `--source-ref refs/heads/main`), refuses on any failure, and only then launches Setup. Document it as the recommended install path, with the *download, read, run* form first, and keep the direct download and the manual `gh attestation verify` step as alternatives.
3. **Decide separately** whether to turn on immutable releases (option 9) and whether to add a winget manifest later (option 2).

Threat model this covers, provided the check also ties the file to the requested release (that binding is only as trustworthy as the release tag it resolves: immutable releases, #155, or a tag ruleset protect the tag, per GitHub's documentation and not tested here; a lightweight tag points at its commit directly, an annotated tag has to be resolved to its commit first): a replaced or tampered `Setup.exe` (with or without a replaced bundle), network tampering (assuming TLS itself is not broken), and a stale checksum. It does **not** cover a compromised repository, workflow or maintainer account (a valid attested malicious build), a user who copies a command from an altered page, or a machine that is already compromised. It does not remove the SmartScreen prompt for a user who downloads `Setup.exe` in a browser.

### Follow-up issues

1. #153: publish the installer attestation bundle as a release asset (small workflow change).
2. #154: add `scripts/install.ps1` and document it (depends on #153; tests for the pinned hash and the refusal paths).
3. #155: decide whether to enable immutable releases and what the preview flow needs.

## Not verified

- The behaviour of SmartScreen and Smart App Control for an unsigned installer, with or without Mark of the Web; `winget`'s own handling of an unsigned installer.
- That a script-downloaded `Setup.exe` actually launches without a prompt on a clean Windows 11 machine, and under `AllSigned` or AppLocker policies.
- The `winget-pkgs` submission rules beyond the documentation summary, and the current token requirements.
- Immutable releases on this repository (not enabled; the preview flow's interaction was reasoned from the workflow, not tried).
- An `install.ps1` itself: only the verification step it would run was exercised, with a locally extracted `gh`.

## Reproduction (networked machine)

```sh
tag=v1.5.0
base="https://github.com/qvotaxon/ai-session-stats/releases/download/$tag"
curl -sSLO "$base/SessionInsights-Setup.exe"; curl -sSLO "$base/SessionInsights-Setup.exe.sha256"
sha256sum -c SessionInsights-Setup.exe.sha256
digest="$(sha256sum SessionInsights-Setup.exe | cut -d' ' -f1)"
signer=qvotaxon/ai-session-stats/.github/workflows/package-release.yml

# The online form needs a login (exit code 4 without one):
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow "$signer" --deny-self-hosted-runners

# The attestation is readable without a token (60 requests per hour per address):
curl -s -H "Accept: application/vnd.github+json" "https://api.github.com/repos/qvotaxon/ai-session-stats/attestations/sha256:$digest" > attestation.json

# Extract the bundle with UTF-8 handled exactly, then verify with a pinned root and no login:
python -c "import json,sys; b=json.load(open('attestation.json',encoding='utf-8'))['attestations'][0]['bundle']; open('installer.bundle.jsonl','w',encoding='utf-8',newline='\n').write(json.dumps(b,separators=(',',':'))+'\n')"
gh attestation trusted-root > trusted_root.jsonl
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow "$signer" --deny-self-hosted-runners --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl

# Tie the file to the release: the tag's commit (v1.5.0 is a lightweight tag) and the default branch.
commit="$(git ls-remote https://github.com/qvotaxon/ai-session-stats.git "refs/tags/$tag" | cut -f1)"
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow "$signer" --deny-self-hosted-runners --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl --source-digest "$commit" --source-ref refs/heads/main
# A different digest or ref must fail:
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl --source-digest 0000000000000000000000000000000000000000
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl --source-ref refs/heads/release

# Tamper, wrong signer and wrong repository must each fail:
cp SessionInsights-Setup.exe tampered.exe && printf x >> tampered.exe
gh attestation verify tampered.exe --repo qvotaxon/ai-session-stats --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/release.yml --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl
gh attestation verify SessionInsights-Setup.exe --repo some-other/repo --bundle installer.bundle.jsonl --custom-trusted-root trusted_root.jsonl

# Are releases immutable? (not today)
gh api repos/qvotaxon/ai-session-stats/immutable-releases
gh release verify v1.5.0 --repo qvotaxon/ai-session-stats
```
