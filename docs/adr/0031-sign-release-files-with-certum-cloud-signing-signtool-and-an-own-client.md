# ADR-0031 – Sign release files with a Certum cloud certificate, signtool and a small client of our own

## Status

Proposed (2026-12-26). Becomes Accepted when the owner says so, after Certum has answered whether an own client is allowed (#715).

## Prologue (Summary)

In the context of releasing the Windows app, facing the "Unknown publisher" that Windows shows for unsigned files and a certificate whose private key never leaves Certum's cloud, we decided for `signtool` with a small client of our own that asks Certum to sign only the digest, to achieve signed and timestamped release files without third-party code near the credentials, accepting that we depend on a protocol Certum does not document and may not allow.

## Discussion (Context)

### Background and constraints

- The owner ordered a Certum Open Source Code Signing certificate in the cloud. There is no key file: signing needs a login with a one-time code. Certum offers no official integration for a build pipeline.
- The certificate is valid for one year. Certum allows it only for software that is not distributed commercially.
- Releases are built by `package-release.yml` on GitHub-hosted runners, and the updater and `scripts/install.ps1` check that workflow as the signer of the provenance. Signing therefore stays in that workflow.
- Certum's Certification Practice Statement (section 9.6.3, version 8.5) commits a subscriber to exchange information with Certum's certification authorities only by means of the software Certum recommends. Whether a signing request of an own client falls under this is not stated.

> TODO: confirm Certum's written answer on whether an own client is allowed. The client is not built before the owner has decided whether to wait for it.

### Requirements and non-goals

- A stable release with a missing or failed signature is not published. A preview build is not signed and needs no credentials.
- The credentials are never in the repository, a log, a command line or an artifact.
- Non-goals: signing PowerShell scripts, signing files of other makers, and removing the SmartScreen warning.

### Options considered

1. **A small client of our own together with `signtool` (chosen).** `signtool sign /dg` writes the digest, the client has Certum sign it, `signtool sign /di` puts the signature into the file and `signtool timestamp` adds the timestamp.
2. **`ssign`, a third-party tool, pinned to a reviewed commit.** Rejected as first choice: third-party code would receive the credentials. It stays the fallback for a technical fault in our own client. It uses the same undocumented protocol, so it does not help if Certum forbids other software.
3. **Automating SimplySign Desktop, Certum's own program.** Rejected for now: it needs a graphical login on a runner, and this was not investigated. It is the first thing to investigate if Certum does not allow an own client.
4. **Another certificate or signing provider.** Rejected: the certificate is already ordered.
5. **No signing.** Rejected: users keep seeing "Unknown publisher".

### The undocumented protocol

The only description of Certum's login and signing requests that was used is the source of `ssign`, which its author reverse-engineered. It can change without notice.

> TODO: confirm the protocol, including that no PIN is asked and that two logins in one run are accepted, with the issued certificate on the owner's machine.

That login also uses a client id and secret that belong to the vendor's application.

> TODO: confirm that we may use them, or get our own from Certum. Their values are never written into the repository.

## Solution (Decision)

- A stable release signs, with an RFC 3161 timestamp, the three executables, the app's own five libraries (`SessionInsights.Web.dll`, `SessionInsights.Application.dll`, `SessionInsights.Domain.dll`, `SessionInsights.Infrastructure.dll`, `SessionInsights.ServiceDefaults.dll`) and the installer. The issue names the executables and the installer; the owner added the five libraries (relayed; the issue does not say so yet).
- Signing happens before anything records a hash of a file.
- `tools/signing/sign-files.ps1` runs `signtool`. It never sees a credential: the client, a separate step, turns each digest into a signature.
- The client will use no third-party packages, send the credentials and the access token only to Certum's own host, and refuse a redirect or link to any other host.
- The credentials are secrets of a GitHub Environment that allows deployments from `main` only and needs the owner's approval. The jobs that use them do not check out or build the repository.
- The uninstaller and Setup's temporary program stay unsigned: Inno Setup creates them while it compiles, so signing them needs an extra compile pass, a third signing round and a third approval.
- The PowerShell scripts stay unsigned. The updater already checks where each download comes from, the signed installer protects the copies inside it, and a script signature helps only on a machine that already trusts this publisher.
- Libraries of other makers that are not signed stay unsigned: our signature would present their work under our name, and a harmful one could get the certificate revoked for our own files too.
- We will not use a second method that publishes unsigned files when signing fails.

Two deliberate deviations from the usual engineering rules:

- **An own sign-in flow** instead of a standard library: no supported automated login was found, and the client follows the one Certum's service expects.
- **Writing to the console** instead of a logger: a command-line tool without packages has none, and it writes short status lines that hold no secret.

### Implementation notes

A trial in CI with a throwaway self-signed certificate, whose key only ever existed in memory, showed with the `signtool` of Windows SDK 10.0.26100.0:

- `signtool sign /dg` takes the public certificate alone, as PEM, and fails when the certificate is neither passed as a file nor in a certificate store.
- The `.dig` file holds the SHA-256 digest in base64, and `signtool sign /di` accepts the RSA PKCS #1 v1.5 signature of that digest in base64 in `.dig.signed`. It refuses `/fd` next to `/di`.
- This works for an executable, a library and a self-contained single-file executable, and the signed executables still start.
- `signtool sign /di` does not check the signature it is given: it puts in a signature made with another key without an error, and Windows then reads the file as not signed. The check of each signature before publishing is therefore required, and the client will also check each signature against the certificate before it writes it.

The trial does not prove a trusted chain, a real timestamp or anything on Certum's side. It also did not isolate the rejection of a missing timestamp: its untrusted file already fails on the certificate chain.

## Consequences (Results)

### Positive

- Windows names the publisher of the installer and the executables.
- Only the digest leaves the runner, and no third-party code handles the credentials.

### Negative

- Certum does not document the protocol, so a change on its side stops releases until the client is changed. Certum may also forbid an own client, and in the worst case revoke the certificate.
- A security fix cannot be released while signing is broken.
- Each stable release needs two approvals: one for the application files and one for the installer, which is built in between.
- The signature shows the certificate holder's name to every user.
- The uninstaller, Setup's temporary program, the scripts and some libraries of other makers stay unsigned. A company rule that allows only signed files can still block them.
- A new certificate has no reputation yet, so the SmartScreen warning can stay for a while.

### Follow-ups

- Ask Certum whether an own client on its signing host is allowed, and whether the vendor's client id and secret may be used. Owner, before any real login.
- Make one real signature on the owner's machine before the workflow is built on this method. Owner, when the certificate is issued.
- Renew the certificate and change the expected thumbprint. Owner, yearly, before it expires. Files with a timestamp stay valid.
- Consider signing the uninstaller. Owner, after the first signed release.
