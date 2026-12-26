# ADR-0031 – Sign the installer by hand with Certum's own program and check it in the release workflow

## Status

Proposed (2026-12-26). Becomes Accepted when the owner says so (#715).

## Prologue (Summary)

In the context of releasing the Windows app, facing the "Unknown publisher" that Windows shows for unsigned files and a certificate whose private key stays in Certum's cloud, we decided for the maintainer signing the installer by hand with Certum's own program and the release workflow checking that file before publishing it, to achieve a signed installer with no signing credentials in GitHub, accepting a manual step in every stable release and a smaller provenance claim for the installer.

## Discussion (Context)

### Background and constraints

- The owner has ordered a Certum Open Source Code Signing certificate in the cloud. There is no key file: signing needs a login with a one-time code. Certum offers no official integration for a build pipeline.
- The certificate is valid for one year. Certum allows it only for software that is not distributed commercially.
- Certum's Certification Practice Statement (section 9.6.3, version 8.5) commits a subscriber to exchange information with Certum's certification authorities only by means of the software Certum recommends.
- Releases are built by `package-release.yml` on GitHub-hosted runners. The updater and `scripts/install.ps1` check that workflow as the signer of the provenance.
- A published release cannot be changed, so a file has to be signed before publication.

### Requirements and non-goals

- A stable release with a missing or wrong signature on the installer is not published. There is no fallback to an unsigned installer.
- A preview build is not signed.
- No signing credentials are stored in GitHub.
- Signing is introduced in phases: first by hand, then with one command that downloads, signs and uploads while the maintainer logs in and approves, then with more automation if there is a safe way that Certum allows.
- Non-goals: signing PowerShell scripts, signing files of other makers, and removing the SmartScreen warning.

### Options considered

1. **The maintainer signs with Certum's own program, SimplySign Desktop, and the workflow checks the result (chosen).**
2. **A small signing client of our own together with `signtool`.** Rejected: it depends on a login and signing protocol that Certum does not document, the practice statement above may not allow it, and it needs the credentials in GitHub.
3. **`ssign`, a third-party signing tool.** Rejected: third-party code would receive the credentials, and it uses the same undocumented protocol.
4. **Automating SimplySign Desktop on a runner.** Rejected for now: it needs a graphical login on a runner, and this was not investigated.
5. **Accepting any file with a valid signature.** Rejected: a valid signature does not show that the file is the one the workflow built.
6. **Building the whole installer on the maintainer's computer.** Rejected: the provenance checks in the updater and in `scripts/install.ps1` would no longer hold.
7. **Another certificate or signing provider.** Rejected: the certificate is already ordered.
8. **No signing.** Rejected: users keep seeing "Unknown publisher".

## Solution (Decision)

### What we will do

- GitHub builds the installer as before. In a stable release it hands it over under the name `unsigned-installer`, which the publish job does not download.
- A job `signed`, between building and attesting the installer, waits for the maintainer's approval in the existing `release` environment.
- The maintainer signs the installer on their own computer with an RFC 3161 timestamp, using SimplySign Desktop, and adds it to the draft release.
- The job takes that file from the draft, checks it with `tools/signing/check-signed-file.ps1` against the installer the workflow built, and only then writes its checksum and passes it on to be attested and published.
- The expected certificate thumbprint is in `tools/signing/certificate-thumbprint.txt`, so that a change of certificate is reviewed. Until the certificate exists the file holds a placeholder, which the check refuses.

The check accepts the file only when all of this holds:

- It starts with exactly the built file, apart from the CheckSum field and the Certificate Table entry.
- After that come only zero padding and one certificate table of at most 32 KB, which ends at the end of the file.
- The signature has one signer, uses SHA-256, holds no certificate outside the signer's chain, and has one RFC 3161 timestamp and no other unsigned attribute.
- Windows reports the signature as valid, and the signer is the certificate with the expected thumbprint.

### What we will not do

- We will not sign preview builds.
- We will not sign the uninstaller for now, or the temporary copy of itself that Setup runs. Inno Setup creates them while it compiles, so signing the finished installer does not cover them.
- We will not sign the three executables or the app's own five libraries in the first signed release. They follow in the release after it.
- We will not sign PowerShell scripts, or files of other makers.
- We will not publish an unsigned installer as a stable release when signing fails.

### Implementation notes

The check proves that every byte of the installer that was there before signing is the byte the workflow built, apart from the two fields named above. It does not prove that nothing else is in the file:

- The CheckSum field is not compared.
- Inside the certificate table some data is protected by no signature, such as revocation lists and unsigned parts of the timestamp. This can be free data of many kilobytes. Only the limit of 32 KB on the whole table bounds it. Windows and Setup do not execute it.
- The check does not ask whether the certificate has been revoked.

> TODO: confirm with the issued certificate that Certum's signature passes the check, and that the signed installer installs with Windows' protection switched on.

> TODO: confirm in a trial that the job can download the file from a draft release after the approval.

## Consequences (Results)

### Positive

- Windows names the publisher of the installer.
- No signing credentials are stored in GitHub, and no code of ours or of a third party handles them.
- The update archive is still built and attested entirely on GitHub.

### Negative

- Each stable release waits for the maintainer to sign, and asks for one more approval. Without the maintainer there is no stable release, also not for a security fix.
- For the installer the claim is smaller than before: its attestation shows that the workflow checked and attested the file, not that GitHub produced every byte, because the signature is added outside GitHub.
- The signature shows the certificate holder's name to every user, and published releases cannot be changed. Certum's practice statement (section 4.4.2) also says that it publishes each issued and accepted certificate.
- The signed installer is a workflow artifact before the release is published, and signed-in users can download artifacts of a public repository.
- The uninstaller, Setup's temporary copy, the executables and libraries inside the installer, and the scripts stay unsigned. Security software or a company rule that allows only signed files can still block them.
- A new certificate has no reputation yet, so the SmartScreen warning can stay for a while.
- When a release waits for the signed file, only "Re-run failed jobs" continues it. "Re-run all jobs" builds no new installer and leaves the draft behind.

### Follow-ups

- Look at the certificate's fields before confirming the activation, then run the trials: check a signed copy of a published installer, install it, and try the hand-over from a draft release. Owner, when the certificate is issued.
- Set the real thumbprint. Owner, before the first signed release.
- Update the README, `SECURITY.md`, the user guide and the install script texts. They ship with the first signed release, not earlier.
- Sign the executables and the five libraries, in their own issue. Owner, in the release after the first signed one.
- Add the one-command pipeline, and later more automation, each in its own issue. Owner, after the first signed release.
- Consider signing the uninstaller. Owner, after the first signed release.
- Renew the certificate and change the expected thumbprint. Owner, yearly, before it expires. Files with a timestamp stay valid. After a revocation, put the placeholder back.
