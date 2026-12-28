# ADR-0031 – Sign the app and its installer in the release workflow with a one-time code for each release

## Status

Proposed (2026-12-26). Becomes Accepted when the owner says so (#715).

## Prologue (Summary)

In the context of releasing the Windows app, facing the "Unknown publisher" that Windows shows for unsigned files, Smart App Control that checks every program and library on its own, and a certificate whose private key stays in Certum's cloud, we decided for signing in one job of the release workflow with a one-time code that the maintainer gives for each stable release, to achieve signed programs, libraries, uninstaller and installer with no stored seed or password, accepting that each stable release needs the maintainer and rests on a login option that Certum does not document.

## Discussion (Context)

### Background and constraints

- The owner has a Certum Open Source Code Signing certificate in the cloud. There is no key file: signing needs a login with a one-time code. Certum offers no official integration for a build pipeline.
- The certificate is valid for one year. Certum allows it only for software that is not distributed commercially.
- Certum's Certification Practice Statement (section 9.6.3, version 8.5) commits a subscriber to exchange information with Certum's certification authorities only by means of the software Certum recommends.
- Releases are built by `package-release.yml` on GitHub-hosted runners. The updater and `scripts/install.ps1` check that workflow as the signer of the provenance.
- A published release cannot be changed, so a file has to be signed before publication.
- With Smart App Control on, Windows checks every program and library separately. A signed installer alone leaves the files inside it unsigned.

### Requirements and non-goals

- A stable release with a missing or wrong signature is not published. There is no fallback to unsigned files.
- A preview build stays unsigned and needs nothing from the maintainer for signing.
- No seed and no password is stored in GitHub.
- The attestations that users check today stay, and are made over the signed files.
- Non-goals: signing PowerShell scripts, and removing the SmartScreen warning.

### Options considered

1. **Sign on a GitHub-hosted runner with Certum's own program, SimplySign Desktop, and a one-time code for each release (chosen).** An earlier version of this record rejected this as "for now", because it needs a login in a desktop program on a runner and it had not been investigated. Trials have since investigated it.
2. **The maintainer signs the installer on their own computer, and the workflow checks the result.** This was the earlier decision of this record. Rejected: it signs only the installer by hand, leaves the programs and libraries inside it unsigned, and adds the signature outside GitHub, so the claim of the installer's attestation is smaller.
3. **A small signing client of our own together with `signtool`.** Rejected: it depends on a login and signing protocol that Certum does not document, and the practice statement above may not allow it.
4. **`ssign`, a third-party signing tool.** Rejected: third-party code would receive the credentials, and it uses the same undocumented protocol.
5. **A stored seed, so that the workflow makes the codes itself.** Rejected: whoever obtains the seed can sign without the maintainer.
6. **The maintainer's computer as a self-hosted runner.** Rejected: the updater and `scripts/install.ps1` refuse an attestation of a self-hosted runner, and a public repository would run its jobs on that computer.
7. **Two signing jobs, one for the app and one for the installer.** Rejected: each job needs its own login, so each release would need two codes.
8. **Signing by Inno Setup itself while it compiles.** Rejected: our script has to run every signing call with its own time limit, and a job without a login has to compile the same installer with an uninstaller that is already signed.
9. **Accepting any file with a valid signature.** Rejected: a valid signature does not show that the file is the one the workflow built.
10. **Building the whole installer on the maintainer's computer.** Rejected: the provenance checks in the updater and in `scripts/install.ps1` would no longer hold.
11. **Another certificate or signing provider.** Rejected: the certificate is already ordered.
12. **No signing.** Rejected: users keep seeing "Unknown publisher".

## Solution (Decision)

### What we will do

- One job, `sign`, signs for each stable release the app's programs and libraries, the unsigned libraries of other makers, the uninstaller and the installer, with one login. The list `tools/signing/unsigned-files.json` decides which programs and libraries are signed. A file that already has a valid signature is left alone.
- `sign` waits for the maintainer's approval in its own environment, `signing`. It installs a pinned SimplySign Desktop, checked on its hash and publisher, and a pinned Inno Setup. It does not build the app's code, restores no packages and runs no action while the login is open.
- SimplySign Desktop does the login and `signtool` signs through it. We write no signing client of our own. Our scripts only carry the one-time code to that program.
- The maintainer sends the code with `tools/signing/send-code.ps1`. It passes through GitHub, encrypted to a key that the job makes for that attempt. No seed or password is stored.
- The email address of the maintainer's Certum account is stored as a secret of the environment `signing`. It is used only for the login. The maintainer can delete it at any time. Its value is not written in the repository.
- A job `signed`, without a login, checks that each signed file is the built file plus a signature of the expected certificate. It compiles the installer again from the final archive and compares it with the signed one.
- The archive, its checksum, the SBOM and the attestations are made after signing. The attestations stay as they were: build provenance of the archive and of the installer, and the SBOM attestation of the archive.
- A job checks before publishing that the updater of 1.12.2 accepts the final archive.
- A stable release is published from its own environment, `publish-stable`, after its own approval. Before publishing, the workflow verifies the attestations and compares the files of the draft with the checked ones.
- The expected certificate thumbprint is in `tools/signing/certificate-thumbprint.txt`, so that a change of certificate is reviewed.

The check accepts a signed file only when all of this holds:

- It starts with exactly the built file, apart from the CheckSum field and the Certificate Table entry.
- After that come only zero padding and one certificate table of at most 32 KB, which ends at the end of the file.
- The signature has one signer, uses SHA-256, holds no certificate outside the signer's chain, and has one RFC 3161 timestamp and no other unsigned attribute.
- Windows reports the signature as valid, and the signer is the certificate with the expected thumbprint.

### What we will not do

- We will not sign preview builds. The workflow has an input for a signed preview, which nothing sets.
- We will not sign PowerShell scripts.
- We will not publish unsigned files as a stable release when signing fails.
- We will not store a seed or a password.

### Implementation notes

**Why the typed code cannot change what is built.** The code is not an input of the run. It arrives after the files to sign are built, and after their checksums are compared with what the earlier jobs gave. It is accepted only as six digits, for one run and one attempt, and is used only to log in. It is therefore left out of the provenance on purpose.

**What passes on a command line.** The account's email address and the one-time code stand on a command line of the runner that is thrown away after the job.

**What the check does not prove.** It proves that every byte of a file that was there before signing is the byte the workflow built, apart from the two fields named above. It does not prove that nothing else is in the file:

- The CheckSum field is not compared.
- Inside the certificate table some data is protected by no signature, such as revocation lists and unsigned parts of the timestamp. This can be free data of many kilobytes. Only the limit of 32 KB on the whole table bounds it. Windows and Setup do not execute it.
- The check does not ask whether the certificate has been revoked.
- The contents of a finished installer are not read. That the installer holds exactly the signed files rests on the second compile giving the same bytes.

**What the trials showed.**

- SimplySign Desktop can log in with a one-time code on a GitHub-hosted Windows runner, with a command-line option that Certum does not document.
- With the maintainer's certificate, one job made 26 timestamped signatures in one login, with Setup compiled in between and no PIN. A second compile on the same machine gave the same bytes. Nothing signed was uploaded.
- With a throwaway certificate, Inno Setup made the same installer, byte for byte, on two GitHub-hosted Windows runners with the same runner image.
- A job with read access only can receive and read a message sent in this way. That trial used made-up digits and no login.

> TODO: confirm in the run of the first signed release: the workflow's own scripts with real signatures, equal bytes on two machines with the real signature, one login for a full release, and that the signed installer installs and runs with Smart App Control on.

## Consequences (Results)

### Positive

- Windows names the publisher of the installer, the uninstaller, and the programs and libraries.
- No seed and no password is stored in GitHub.
- The files are built, signed, packaged and attested in the release workflow. No file is signed outside it.

### Negative

- Without the maintainer there is no stable release, also not for a security fix. Each stable release asks for the code and for more approvals.
- The login rests on an option that Certum does not document. It can disappear in any version of SimplySign Desktop. A pinned version helps only while Certum serves it.
- The signature is calculated in Certum's cloud, so the attestation does not say how that was done.
- This project's certificate signs the libraries of other makers. The certificate holder answers for what is signed.
- Under Certum's rules a certificate can be revoked, in some cases with a date in the past. Releases signed after that date then lose their valid signature. How likely that is here is not known.
- The signature shows the certificate holder's name to every user, and published releases cannot be changed. Certum's practice statement (section 4.4.2) also says that it publishes each issued and accepted certificate.
- The signed files are workflow artifacts before the release is published, and signed-in users can download artifacts of a public repository. They are kept for 7 days.
- A newer runner image can make the installer differ between two jobs. The release then stops.
- PowerShell scripts stay unsigned. Security software or a company rule that allows only signed files can still block them.
- A new certificate has no reputation yet, so the SmartScreen warning can stay for a while.

### Follow-ups

- Test the signed files before approving the publish job. Owner, at each stable release, as `CONTRIBUTING.md` describes.
- Update the README, `SECURITY.md`, the user guide and the install script texts. They ship with the first signed release, not earlier.
- Renew the certificate and change the expected thumbprint. Owner, yearly, before it expires. Files with a timestamp stay valid. After a revocation, put the placeholder back.
- Review each new line in `tools/signing/unsigned-files.json`, because this project signs that file. Owner, at the pull request that adds it.
