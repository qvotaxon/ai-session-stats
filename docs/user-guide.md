# User guide

How to install, use, check and troubleshoot Session Insights. The [README](../README.md) has the short version, including [what it does with your data](../README.md#your-prompts-are-your-business).

- [Install](#install)
- [Verified install](#verified-install)
- [Updates](#stable-updates)
- [Verify a release](#verify-a-release)
- [Dashboard and MSDC harness health](#dashboard-and-msdc-harness-health)
- [Reports](#reports)
- [Evolve](#evolve-find-skill-opportunities)
- [Usage history](#usage-history)
- [Using Session Insights at work](#using-session-insights-at-work)
- [Windows notifications](#windows-notifications)
- [Troubleshooting](#troubleshooting)

## Install

Download `SessionInsights-Setup.exe` from the [latest release](https://github.com/qvotaxon/ai-session-stats/releases/latest) and run it. No admin rights or .NET install are needed. It installs to `%LOCALAPPDATA%\SessionInsights\app`, starts the server and tray icon at every logon, and offers to open the dashboard. The Start Menu shortcut and the installer's **Open Session Insights** option show a local startup page while the server starts, and open the dashboard in a new tab once the server answers. On the first start after an install or update this can take up to about three minutes, so there is no need to click again. The tray icon does the same when the server is down. A page opened from a notification while the server starts ends on "If the dashboard does not open in a new tab, open Session Insights from the tray icon or the Start Menu": do exactly that once the server runs. If the server does not answer in time, the startup page says so; start Session Insights from the Start Menu, or choose **Restart** in the tray icon menu. If another program is using the dashboard port, Session Insights opens nothing. The tray tells you when you open the dashboard from its icon; the Start Menu and a notification may show no message. If the server stays unavailable, check that Session Insights is running. Windows SmartScreen may warn, also about a signed file: a signature does not guarantee that SmartScreen stays silent ([Microsoft on SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)). Check the signature first (see [Check the signature](#check-the-signature)), and choose **More info** and then **Run anyway** only when that check passes. The installer of a version before 1.13.0 is not signed, so it cannot pass; use the [verified install](#verified-install) for it. Uninstall from Windows **Installed apps**: it removes the app, the scheduled tasks, tray icon and Start Menu shortcut, and deletes the data (token, reports, logs) under `%LOCALAPPDATA%\SessionInsights`. The result is not checked, so a file that another program holds open can stay behind without a message. Look in that folder afterwards if you want to be sure. Uninstalling leaves the `statusLine` entry in your Claude Code settings, and a copy that Copilot CLI saved of a report or Evolve run if one is still there: read [what uninstalling removes and leaves](../README.md#what-is-stored-and-for-how-long) before you uninstall. If you configured another data folder, read [Uninstall with another data folder](#uninstall-with-another-data-folder). **Quit Session Insights** in the tray menu stops the server and the tray icon; the Start Menu shortcut starts them again.

For a first install that is checked before it runs, use the verifying install script below instead of running the installer you downloaded.

Updates are applied from the tray or the dashboard, not by the installer, so you only need Setup once, with one exception: an install that was only updated to the version that adds [Windows notifications](#windows-notifications) needs Setup run again to register them. Setup also installs a pinned GitHub CLI and the Sigstore trusted root to `%LOCALAPPDATA%\SessionInsights\tools`, outside the app folder; the tray uses them to verify updates (see [Verify a release](#verify-a-release)). The GitHub CLI is MIT licensed; its licence is in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

### Uninstall with another data folder

If you configured another data folder (the `SessionInsights__DataRoot` environment variable or the app's `DataRoot` setting), uninstalling from **Installed apps** also removes the files Session Insights made there: the usage history, the consent record, reports, logs, the access token, settings and the small status files. It knows them by their name and, where another program could use the same name, by their content.

- The folder itself stays, and so does every file Session Insights did not make. It does not follow links or junctions.
- A message after the uninstall names what stayed: a file that could not be deleted, a link, or a file with one of our names whose content does not look like ours (a damaged file of Session Insights can be one), and another file in the usage history folder, for example one Session Insights renamed to keep it apart from its own. It shows at most 20 names. Delete those yourself if you do not need them.
- If the folder cannot be reached (for example a drive or share that is not connected), the message says so and nothing in it is deleted. If the uninstaller cannot tell whether it worked, the message says that files can still be there.
- Only the folder that is configured at the time of the uninstall is cleaned. A folder you used earlier, or one whose variable you removed before uninstalling, is not known. Withdrawing, **Clear** and **Export** do not reach an earlier folder either.
- Copies in backups and in the history of a sync service stay.
- If two installs share the folder (a folder synchronised between computers, a share, or two Windows accounts), uninstalling one deletes the files of both.
- A copy run from a source checkout keeps its data.

## Verified install

`scripts/install.ps1` downloads the installer, checks where it came from, and only then runs it. It needs no `gh` and no login on the machine. It downloads a pinned GitHub CLI to a temporary folder (checking its SHA-256 against a constant in the script), downloads `SessionInsights-Setup.exe` and its attestation bundle `SessionInsights-Setup.exe.sigstore.json` for a stable release, resolves the commit of that release's tag, and runs `gh attestation verify` with the repository, the packaging workflow as signer, no self-hosted runners, the bundle, and that commit. That `gh` is run by its absolute path from the temporary folder, never one found on `PATH`, with its own configuration, cache and state folders inside that folder and without the environment variables that select another GitHub host, repository or token; proxy settings and the rest of the environment are passed on, so a corporate proxy keeps working. If anything fails it stops before Setup starts. The temporary files are removed when it finishes, on a best-effort basis: it retries, and names the folder if something could not be removed. It is hosted in this repository and fetched from GitHub, like the installer and the updater.

Download it, read it, then run it:

```powershell
Invoke-WebRequest -Uri https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 -OutFile install.ps1
# read install.ps1 first, then:
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

`-Version 1.6.0` installs a specific stable release; without it the latest stable release is used. A one-line form exists, `irm https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 | iex`, but it runs remote code you have not read, so prefer the form above. Run that way, the script's functions and variables stay in your PowerShell session afterwards (it does not change your error or progress preferences), and on older Windows PowerShell it adds TLS 1.2 to the session's security protocols.

What the script verifies: the installer matches an attestation made by this repository's packaging workflow on a GitHub-hosted runner, for the commit of the release you asked for. From version 1.13.0 the release run signs the installer before it attests it, so the attestation covers the signed file. What it does not: that the code is harmless, or that the repository, its workflows or its maintainers' accounts are uncompromised; the script does not check the installer's code signature. It does not mark the downloaded file as coming from the internet, as a browser download would. It needs `github.com`, `api.github.com`, `tuf-repo-cdn.sigstore.dev` and `tuf-repo.github.com`, and GitHub's unauthenticated API limit of 60 requests per hour is enough for it. It refuses a release that publishes no installer bundle, so it works for releases from the first one that carries the bundle (release 1.5.0 and earlier have none); for those, and as an alternative to the script, download `SessionInsights-Setup.exe` directly or verify it by hand as described under [Verify a release](#verify-a-release).

The web server starts before report history is restored and sessions are indexed. Opening
http://127.0.0.1:5180 (or http://localhost:5180) directly, from a bookmark or in a tab you open by hand, shows
"Open Session Insights from the Start Menu or the tray icon": open the dashboard from the
Start Menu shortcut or the tray icon instead. After an update, tabs that are already open
need to be reopened the same way. As with any local website, the address cannot respond
before the server process starts listening; the installed launch paths cover that earlier
gap with their local startup page. A source install has no Start Menu shortcut: add the tray
icon with `scripts\install-tray.ps1` (or `scripts\update.ps1 -Tray`) and open the dashboard
from it.

## Stable updates

After installing a release and registering the tray icon, the server checks GitHub for a stable update at startup and every four hours, and never more than once every 15 minutes. The tray and the browser only read its result and never ask GitHub themselves. Use **Check for updates** in the tray or under **Settings** (**Version**) to check on demand, then **Update to vX.Y.Z** to apply it. The dashboard asks you to confirm and refuses while a report or Evolve run is still going; update when it has finished. Before an update starts, from the dashboard or the tray, the server checks for a newer release, with the same 15-minute minimum. If there is one, the update does not start: the dashboard says that the available update changed, and the tray names the newer release so you can choose it. If the check fails, the update starts and the updater decides. The dashboard starts the updater through a temporary scheduled task that removes itself, and reloads the page when the new version is running. If the server is not back after five minutes, the dashboard says whether it is unreachable or still on the old version, with **Try again**. The tray remembers the last release it told you about in one registry value (`LastNotifiedUpdateTag`, only a version tag) so it notifies once; uninstalling removes it. The updater downloads only assets attached to this repository's HTTPS releases, verifies the archive SHA-256 and its build provenance before extraction, and performs the file swap in a detached process. Provenance is mandatory: the updater verifies the archive with the installed `gh attestation verify` against the attestation bundle published alongside the release, and refuses the update, leaving the current install untouched, if the verifier is missing, unresponsive or cannot start, if the release has no bundle, or if the verification fails (see [Verify a release](#verify-a-release)). The previous application folder is kept as a backup; user data under `%LOCALAPPDATA%\SessionInsights` remains outside the app folder. If the new server does not pass its health check within 180 seconds, the updater restores the previous app and scheduled tasks. Update status and failures are shown in a tray balloon or dialog and recorded in `update.log`.

### Preview releases

Preview builds are internal test builds. New previews are not published: each one is a draft release that only people with write access to the repository can see, and it is not attested. Older previews were published as public pre-releases on GitHub and stay visible there. They are never offered by **Check for updates**, on either stable or preview installations. An installed preview can update through the tray to the matching stable version or a newer stable version; it will not downgrade to an older stable version. To replace a preview with an older stable version, manually run that stable release's installer. Session Insights does not code-sign preview builds. We tried one preview installer in Windows Sandbox, a disposable Windows: an application control policy of Windows blocked it, and in later runs of that sandbox Smart App Control was on. Use a preview only if you know why you have it.

## Verify a release

Stable release assets carry a signed [build provenance attestation](https://docs.github.com/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (Sigstore) that records the repository, commit, workflow and runner of each artifact, plus an attested SPDX SBOM for the archive. From version 1.13.0 the release run code-signs the installer, the uninstaller, the programs of Session Insights and the libraries that arrive without a signature. It does so before it makes the archive, the checksums, the SBOM and the attestations. The archive, the checksums and the attestations cover the signed files. Session Insights does not code-sign scripts or preview builds. Verify a downloaded asset with the [GitHub CLI](https://cli.github.com/):

```sh
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners
```

`--repo` alone accepts any workflow in this repository. `--signer-workflow` pins the check to the packaging workflow that attests releases, and `--deny-self-hosted-runners` rejects builds from self-hosted runners. To also tie an asset to its release, add `--source-digest <commit of the release tag>` and `--source-ref refs/heads/main`.

Online verification queries GitHub's attestations API and needs `gh auth login`, even for this public repository. For a check that needs no authentication, download the published `SessionInsights-win-x64.zip.sigstore.json` bundle next to the archive and pass it with `--bundle`:

```sh
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-win-x64.zip.sigstore.json
```

The installer has its own published bundle, `SessionInsights-Setup.exe.sigstore.json`, and is verified the same way, again without a login:

```sh
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-Setup.exe.sigstore.json
```

The earlier releases carry no installer bundle: release 1.5.0 is attested but has none, so verify it with the online form above (it needs `gh auth login`), and releases before 1.5.0 carry no attestation at the time of writing.

The tray updater performs this check automatically, with the same signer-workflow and self-hosted-runner flags plus `--source-digest` set to the commit of the release tag it installs (resolved through the GitHub API; the update is refused if it cannot be resolved) and `--source-ref refs/heads/main`, where stable releases are built, after download and before installing, using the published bundle and the verifier described below. The updater also binds the verified archive to the requested release: the application version inside the archive must equal the requested release, and the requested release must be newer than the installed version, otherwise the update is not applied and nothing is replaced. The check is mandatory: the updater never falls back to the SHA-256 checksum alone. If the verifier is not installed, does not respond within two minutes, or cannot start, if the release does not publish its bundle, or if the verification fails, the update is not applied: nothing is extracted or replaced, the current installation is left untouched, the tray is restored, and the dialog says why. Previews are manual installs, are not attested and are never offered by the updater.

The verifier is installed with the app: Setup places a pinned `gh` and the Sigstore trusted root in `%LOCALAPPDATA%\SessionInsights\tools`, outside the folder the updater swaps, so an update can never replace the verifier that checks it. The updater runs that `gh` by absolute path (it does not use a `gh` on `PATH`), with the pinned trusted root, so verifying the published bundle needs no login and no network access. If the pinned root rejects a bundle (it can go stale when Sigstore rotates its root), the updater retries once with the live root, which needs the network, and a failure there is fatal. After an archive has been verified and the new version is healthy, the updater replaces the installed tools with the ones in that archive.

Installs that predate the tools have no verifier. Their first update after this change is started by the older updater already on the machine, which cannot verify it and accepts it on its SHA-256 checksum as before; it runs the new install script, which installs the tools, and the update after that is the first one that is verified. If an install still has no verifier (for example the tools could not be copied), the update is refused with "The provenance verifier is not installed with this copy of Session Insights" and the fix is to run the latest `SessionInsights-Setup.exe` once. If a release has not finished publishing its provenance bundle, the tray reports "The latest release is not ready for update yet. Try again later." and does not offer the update; if the update is started anyway, the updater stops with "The release is missing its application archive, SHA-256 checksum or build provenance bundle. Try again later." In both cases wait for the release to finish publishing and try again. If the installed verifier cannot be started (for example a damaged file), the update is refused with a message that says to run the latest `SessionInsights-Setup.exe` once to reinstall it. The tools include the `gh` licence (MIT, see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)).

### Check the signature

From version 1.13.0 a stable release is code-signed with a timestamp: the installer, the uninstaller, the programs of Session Insights and the libraries that arrive without a signature. The release run signs them before it makes the archive, checksums, SBOM and attestations. A timestamp lets a signature stay valid after the certificate expires ([Microsoft](https://learn.microsoft.com/windows/win32/seccrypto/time-stamping-authenticode-signatures)). Session Insights code-signed nothing in releases before 1.13.0, and does not code-sign preview builds or PowerShell scripts; some files inside a release carry their maker's own signature. Run the commands below in PowerShell. For the checks on a download, put `SessionInsights-Setup.exe` and `SessionInsights-Setup.exe.sha256` in one folder and run the commands there.

**The installer.** Only reads the file.

```powershell
Get-AuthenticodeSignature .\SessionInsights-Setup.exe | Format-List Status, @{ n = 'Publisher'; e = { $_.SignerCertificate.GetNameInfo('SimpleName', $false) } }, @{ n = 'Thumbprint'; e = { $_.SignerCertificate.Thumbprint } }
```

- `Status`: for version 1.13.0 or later, run the installer only when it is `Valid`: the signature is trusted on this PC and the file has not changed since it was signed. Anything else, also `NotSigned`: do not run it, and download it again from the release page. The installer of an older version or of a preview build is not signed and shows `NotSigned`.
- `Thumbprint`: this shows whose certificate it is, and it counts only when `Status` is `Valid`. It should be the one in `tools/signing/certificate-thumbprint.txt` at the tag of the release you downloaded, such as `https://github.com/qvotaxon/ai-session-stats/blob/v1.13.0/tools/signing/certificate-thumbprint.txt`. If it differs, do not run the file, and download it again from the release page. It changes when the certificate is renewed.
- `Publisher`: the maintainer's name, as in the [Licence section of the README](../README.md#licence), not the account name `qvotaxon`; the certificate can add a few words to it. A name alone proves less than the thumbprint.

**The installed files.** Only reads; it counts the programs and libraries in the app, tools and uninstall folders per status and publisher.

```powershell
Get-ChildItem "$env:LOCALAPPDATA\SessionInsights\app", "$env:LOCALAPPDATA\SessionInsights\tools", "$env:LOCALAPPDATA\SessionInsights\uninstall" -Recurse -Include *.exe, *.dll | Get-AuthenticodeSignature | Group-Object Status, { if ($_.SignerCertificate) { $_.SignerCertificate.GetNameInfo('SimpleName', $false) } else { 'no signature' } } | Select-Object Count, Name
```

Expect `Valid` for the programs and libraries in the app and tools folders, under the maintainer's name or the name of a maker who signed their own files (Microsoft signs some of its libraries as `.NET`). There are two exceptions. An update from the tray or the dashboard does not replace the uninstaller, so after an update from a version before 1.13.0 the uninstaller shows `NotSigned`. The installer does not empty the app folder, so if you ran it over a version before 1.13.0, a library that is no longer used can stay behind and show `NotSigned`: `Scalar.AspNetCore.dll`. Our signature on a library from someone else shows who packaged it, not who wrote it.

From version 1.13.0, if any other file is not `Valid`, choose **Quit Session Insights** in the tray menu, do not start the app again, and get the installer again through the [verified install](#verified-install). In an older version or a preview build, the programs of Session Insights and some libraries show `NotSigned`; that is expected. To see which files are not `Valid`:

```powershell
Get-ChildItem "$env:LOCALAPPDATA\SessionInsights\app", "$env:LOCALAPPDATA\SessionInsights\tools", "$env:LOCALAPPDATA\SessionInsights\uninstall" -Recurse -Include *.exe, *.dll | Get-AuthenticodeSignature | Where-Object Status -ne 'Valid' | ForEach-Object { '{0}  {1}' -f $_.Status, (Split-Path $_.Path -Leaf) }
```

**The checksum.** Only reads both files. It prints `True` when they match.

```powershell
(Get-FileHash .\SessionInsights-Setup.exe -Algorithm SHA256).Hash -eq (Get-Content .\SessionInsights-Setup.exe.sha256).Split()[0]
```

If it prints `False`, do not run the installer. A match shows that the download is complete and equal to what the release page lists. It does not show who made it, because both come from the same place.

**The attestation.** The `gh attestation verify` commands under [Verify a release](#verify-a-release) show which repository, workflow and commit a file came from. They change neither the file nor your installation.

## Dashboard and MSDC harness health

**Home** shows four headline figures (sessions active in the last 7 days, sessions indexed, tokens
recorded and tool failures), the three most recently active sessions, the Claude allowance, a
warning when the status line is changed, a warning while [storing usage history is
paused](#when-storing-is-paused), and banners when an update of Session Insights or of the harness is
available. Each
figure and its threshold is defined in [metrics.md](metrics.md). **Harness** (`/harness`) shows
local installed-plugin inventories, observed harness versions, supporting sessions, and attributed
tool/hook failure rates.

Installed versions are read with `claude plugin list --json` and `copilot plugin list --json`.
Historical evidence is separate: Claude versions are inferred from recorded startup/resume hook
paths; Copilot versions identify individual recorded skill invocations. Missing evidence stays
unknown, and a session can contain multiple versions. Historical evidence needs no plugin update
or access to plugin source.

Update checks are not read-only. At startup, every 4 hours, and when you select **Check for plugin
updates**, the backend runs `plugin marketplace update msdc-plugins` for each CLI that has the MSDC
harness installed at user scope. That command contacts the marketplace source, and the backend then
reads the latest `msdc-harness` version from the refreshed catalog. For Claude Code this refreshes
the CLI's own marketplace cache. For Copilot the backend uses a temporary cache that is deleted
afterwards, so the CLI's own cache is not refreshed. `plugin update msdc-harness@msdc-plugins` runs
only after you select that CLI's **Update `<cli>` to `<version>`** button, and the new version is then
verified with `plugin list --json`. Only user-scoped installations are touched: if a CLI also has a
project, local or managed installation, checks and updates are refused for that CLI.

Comparisons keep providers and recorded CLI versions separate. They describe session health,
not proof that the harness caused a failure; project, task, and model differences still matter.
Attribution coverage and supporting sessions remain visible. Lifetime token totals are never
assigned to a harness version. Claude subscription limits are shown only when provided by
Claude Code's local status line; they are never estimated from session tokens.

This feature makes no model calls and sends no telemetry; update checks do contact the plugin
marketplace. It retains only allowlisted version evidence and metrics, not raw hook output or
installation paths. See
[api-contract.md](api-contract.md) for attribution rules and supported CLI metadata shapes.

The dashboard's Claude allowance card reads the 5-hour and 7-day subscription limits from
Claude Code's status-line input. To enable it, add a `statusLine` command to
`%USERPROFILE%\.claude\settings.json` (merge it with existing settings):

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"C:\\Users\\YOUR_NAME\\AppData\\Local\\SessionInsights\\app\\claude-statusline.ps1\""
  }
}
```

Replace `YOUR_NAME` with the Windows account folder name and restart Claude Code. If
`CLAUDE_CONFIG_DIR` is set, add the setting to that directory's `settings.json` instead. That folder must be one of your own folders: if it is not, Session Insights does not start and its start screen names the variable to change.
The script saves only the current limit percentages, reset times, and update time under
`%LOCALAPPDATA%\SessionInsights`; the dashboard refreshes every 15 seconds and marks data
older than 15 minutes as stale. Limits appear when Claude Code supplies them (typically
after a response). This does not read Claude credentials or expose API-credit balances.

An installed copy also checks, at startup and when the dashboard asks, that `claude-statusline.ps1`
still matches the release and that the `statusLine` in your own Claude Code `settings.json` is exactly the
command above. If not, Home shows a warning that says what differs. Only the `statusLine` key is read;
nothing from the file is stored, logged or sent. In **Settings**, an installed copy can also add, after you
confirm the exact rules, `Edit` deny rules to that file so Claude Code's file tools cannot edit the app
folder, the tools folder or the settings file (only `permissions.deny` is touched, the rules can be removed
again, and no backup copy of the file is made). The rule on the settings file also blocks Claude Code's own
edits of that file, for example from `/statusline`. They are not a security boundary for shell commands, and
they are not offered when one of the folders or the file is, or sits under, a junction or symbolic link,
because Claude Code applies deny rules through links on macOS and Linux only. Uninstalling Session Insights
removes exactly these rules from your settings file again, and leaves everything else in it. If it cannot,
for example because the file is not valid JSON at that moment, a message after the uninstall tells you to
remove them yourself with `/permissions` in Claude Code.

### For administrators: pin the status line with Claude Code managed settings

Claude Code runs `claude-statusline.ps1` from the per-user install folder on every status line update, and
any process of the same user can change that script or the `statusLine` setting. This is defence in
depth, not a vulnerability fix: same-user compromise is out of scope (see [SECURITY.md](../SECURITY.md)). An
administrator can raise the bar with Claude Code managed settings, which a user cannot override.

- **Where.** A file `C:\Program Files\ClaudeCode\managed-settings.json`, or the registry value `Settings`
  (a `REG_SZ` holding the same JSON) under `HKLM\SOFTWARE\Policies\ClaudeCode`, for example deployed with
  Intune or Group Policy. Writing either needs local administrator rights, so the user's own account cannot change it.
- **The first managed source wins.** By default Claude Code uses the first source that sets a policy key
  and skips the rest, in this order: server-managed settings from claude.ai, then the HKLM registry policy,
  then `managed-settings.json`. So an HKLM policy takes precedence over the file; put the keys in the
  source that wins, or Claude Code will not read them from the other.
- **A managed `statusLine` wins on its own.** Managed settings sit above every other level, so a `statusLine`
  set there overrides the one in the user's `settings.json` and in project settings.
- **`allowManagedHooksOnly` goes further, and has a price.** It narrows `statusLine` (and `fileSuggestion`) to
  managed settings, but it also blocks every user, project, local and plugin hook. Turn it on only if you
  accept losing those hooks, for example the MSDC harness hooks that users install as plugins.
- **Deny rules.** `permissions.deny` lists merge across levels, so a managed list stays in force next to the
  user's own. Use `Edit(...)` rules: a `Write(...)` rule never matches. On Windows a path is normalised to
  POSIX form (`C:\Users\x` becomes `/c/Users/x`) and an absolute rule starts with `//`. These rules stop
  Claude Code's file tools only. They are not a security boundary for shell commands.

Example `managed-settings.json` for one user (replace `YOUR_NAME`; the paths are per user, so deploy one
file per user or generate it per machine):

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"C:\\Users\\YOUR_NAME\\AppData\\Local\\SessionInsights\\app\\claude-statusline.ps1\""
  },
  "permissions": {
    "deny": [
      "Edit(//c/Users/YOUR_NAME/AppData/Local/SessionInsights/app/**)",
      "Edit(//c/Users/YOUR_NAME/AppData/Local/SessionInsights/tools/**)",
      "Edit(//c/Users/YOUR_NAME/.claude/settings.json)"
    ]
  }
}
```

The dashboard's status line check reads only the user's own `settings.json`. With a managed `statusLine`
and none in the user's file it shows "Claude Code's status line is not set up" once the allowance has
worked; that warning can be ignored. An invalid managed file stops Claude Code from starting, so test it on
one machine first and run `/status` in Claude Code to see which source applies.

Sources (Claude Code documentation, read 2026-12-12):
[managed settings](https://code.claude.com/docs/en/managed-settings.md),
[settings](https://code.claude.com/docs/en/settings.md),
[hooks](https://code.claude.com/docs/en/hooks.md),
[status line](https://code.claude.com/docs/en/statusline.md) and
[permissions](https://code.claude.com/docs/en/permissions.md).

## Reports

A report is a Markdown summary of one session, written by the CLI that the session came from. Nothing runs until
you choose **Generate session report** on the session's page, or **Re-run analysis** for a new version. You can
cancel a run, and download a finished report. Reports are kept in the `reports` folder of the data folder until
you delete them or uninstall, and they can quote your session.

What a run reads and sends depends on the CLI:

- **Claude Code:** the CLI resumes the whole conversation as a throwaway copy, so the full content of the session
  is processed by it.
- **GitHub Copilot CLI:** the CLI gets a digest: up to 60 of your prompts (first 1,000 characters each), the
  session's title, project folder name, recap and statistics, including the names of the skills and subagents it
  used.

The CLI sends this to the AI provider it is set up to use, under that account's terms. Session Insights does not
check which account that is, so for work, use the one your employer approved.

Where it runs:

- A Claude report runs in the session's own project folder, and fails if that folder no longer exists. It loads
  only your own Claude Code settings and `CLAUDE.md`, not the project's settings or `CLAUDE.md`, so an API address
  or sign-in set only in the project is not used. Managed settings still apply. Hooks that your organisation sets in
  Claude Code's managed settings can still run in a Claude run. What the session already recorded, including
  instructions loaded then, is still part of the resumed conversation.
- A Copilot report runs in an empty folder of its own in your temp folder, and Session Insights tries to delete the
  session that Copilot saves for it, also after a cancel or a timeout. Hooks and plugins from your own Copilot setup
  can still run and see the digest. Traces can stay behind in Copilot's own logs. The whole copy can stay behind when
  Session Insights is stopped during a run or can't delete it. When it could not confirm the deletion, or when it was stopped
  during the run, the report card says so and names the report version. If you close, reload or leave the Evolve page
  during a run, there is no place left to say it.
- Copies of earlier runs can still be there: of Copilot reports (since version 1.8.1) and of Evolve runs with Copilot
  CLI (since version 1.4.0) that were cancelled, timed out or interrupted, up to and including version 1.13.0. Session
  Insights does not delete those. To delete a copy, enter `/resume` in Copilot CLI, look for sessions in the folders
  `ai-session-stats-report` and `ai-session-stats-evolve`, and delete them there.

The README lists [how these runs are locked down](../README.md#what-happens-when-you-do-ask-ai).

What goes along, and what stays:

- A Claude report sends the whole session: your prompts, the answers, file contents and command output. By default
  Claude Code sends it to Anthropic. If Claude Code compacted the session, it sends its summary of the older part
  instead of that part.
- A Copilot report sends the digest: the title, project folder name, times, models, token counts, names and counts of
  tools, hooks, subagents and skills, code change counts, premium requests, recap, and up to 60 of your newest prompts
  (the first 1,000 characters of each). By default Copilot CLI sends it to GitHub.
- Session Insights filters nothing out. A password, another person's name or a file path in the session or the digest
  goes along.
- You or your organization can set the CLI to another provider. Session Insights does not check that configuration.
  The provider may be outside the EU and can keep a copy.
- Copilot's own logs and session store may keep parts that Session Insights cannot remove.
- With Claude Code, Session Insights asks it not to save a transcript of the run. Claude Code can still keep some files
  of its own.
- A report is saved in the `reports` folder of your data folder and can quote the session. It stays there until you
  delete it or uninstall. To delete it, remove the folder with that session's ID; it holds every version. Then restart
  Session Insights; until then the report stays in the list.
- A warning above the button says when Session Insights cannot tell whether the session folder of that CLI is yours.
  Start a run then only if the folder holds only your own sessions. The warning is not shown while usage history is on
  and not paused.

Runs from earlier versions: a report on a Claude Code session made with Session Insights 1.7.0 or older left a full
copy of the session with Claude Code. Claude Code removes it after 30 days, unless you set a longer time. A report on a
Copilot session made with 1.8.0 or older added its question and answer to your own Copilot session. Session Insights
hides the first and deletes neither.

## Evolve: find skill opportunities

Open **Evolve** to analyze one session or all Copilot and Claude CLI sessions recorded in the
same project folder. Optional start and end times filter individual requests, so a resumed
session can contribute requests even if it started before the range.

Evolve finds recurring patterns in actual requests and asks the selected, locally installed
Claude Code or GitHub Copilot CLI to draft reusable skill instructions. Analysis does not run
until you explicitly consent. The selected CLI may send those requests to the AI provider it is
configured to use, which Session Insights does not check; Session Insights itself does not call an AI web API. Requests are held in memory for
local analysis and are not returned as such by the Session Insights API, but the session titles it returns
as evidence can contain the first message of an untitled session. The CLI may retain its own
session history. Evolve does not create or install skill files.

What goes along, and what stays:

- A run sends up to 60 of the selected requests (the first 1,000 characters of each) through the CLI you choose, by
  default to Anthropic (Claude Code) or GitHub (Copilot CLI). On a project with sessions of both CLIs it can use
  requests from both, within the times you choose, and sends them all through the CLI you chose.
- With Claude Code, Session Insights asks it not to save a transcript of the run, and does not save the results
  itself. Claude Code can still keep some files of its own.
- Session Insights filters nothing out, so a password, another person's name or a file path in those requests goes
  along. The provider may be outside the EU and can keep a copy. You or your organization can set the CLI to another
  provider; Session Insights does not check that configuration.
- With Claude Code, the run also loads your own `CLAUDE.md` and settings.
- With Copilot CLI, hooks and plugins from your own Copilot setup can see the requests too. Copilot CLI saves a copy of
  the run. Session Insights tries to delete it afterwards, also after a timeout, and says so on the page when it could
  not confirm that. If you close, reload or leave the page during a run, it still tries, but you get no message when
  that fails. If you stop Session Insights during a run, the copy can stay in Copilot CLI and you get no message.
  Copilot's own logs and session store may keep parts that Session Insights cannot remove. See [Reports](#reports) for
  how to delete copies.
- Changing the scope, session, project, times or CLI clears your consent.
- The same folder warning as for reports is shown above the consent, for each flagged folder whose sessions are used.

## Usage history

Usage history is a stored record of figures about your own Claude Code and Copilot CLI sessions, so that
they stay after the CLIs remove old transcripts. It is off until you give permission, and the app works
without it. It never holds prompts, answers, file contents or paths. Keeping the names of
subagents, skills and plugins is a second, separate permission; names that are already in your
transcripts are stored too. The text you are shown before you answer says exactly what is stored, and
**More information** under it has the details.

A session folder you set yourself (a Session Insights option for a Claude Code or Copilot CLI folder, `CLAUDE_CONFIG_DIR` or `COPILOT_HOME`) that is not your own stops the app from starting, and the start screen names the setting. One set in a Session Insights option must also be inside your Windows user folder; one named by `CLAUDE_CONFIG_DIR` or `COPILOT_HOME` need not be. This does not apply to the data folder. A session folder that does not exist yet is accepted when the folder it would be made in passes the same check, or is your profile folder. A link inside a session folder that leads to a network location, or to a folder that is not your own, is not followed, so what it points to does not appear in the app.

### The question

Session Insights asks about usage history in a dialog that opens by itself, once any other dialog is
closed and before the note about what is new.

- Choose **Keep** or **Do not keep**. Neither is chosen in advance. **Close** and Esc count as **Do not
  keep**. A click beside the dialog does nothing.
- After **Keep** it asks about the names, in the same way.
- It asks again only when the text has changed in a way that needs a new answer. When something is
  stored, the dialog shows the folder, the months and the size beside the text. It does not open by itself
  when the record of your answer is lost while something is stored; see
  [When the record of your permission is lost](#when-the-record-of-your-permission-is-lost).
- If your answer cannot be saved, the dialog says why and offers **Try again**. If you close it then,
  nothing is recorded and it asks at the next load.
- It does not open while a session folder cannot be checked; **Settings** says why.

If Session Insights cannot tell that every session folder it reads is yours, the dialog shows a box that
is not ticked: **The session folders Session Insights reads hold only my own sessions.** **Keep** records
nothing without it.

### The Settings card

**Settings** has a **Usage history** card. It shows the state of both permissions and has:

- **Keep usage history** and **Keep names of subagents, skills and plugins.** Switching one on shows the
  text first, with **Keep** and **Cancel**. Switching one off asks for confirmation, withdraws that
  permission and deletes what it covered. Switching usage history off also switches names off, and deletes
  the codes of the session folders you confirmed and the key that makes them.
- **Withdraw and delete**, when usage history is off and something may still be stored or waiting for an
  answer. **Delete names**, when names are still stored while their permission is off.
- **Stored usage history:** the folder, months, rows and size. It can also say that some sessions are no
  longer updated, so that nothing is counted twice, or that a file of the history cannot be read.
- **Clear** deletes the stored history and names and keeps your permission. Usage from before a Clear is not
  added again, unless you switch usage history off and on. A Clear keeps the project key, so rows stored after it can be linked by project to copies
  made before it. If a Clear does not finish, the card offers **Try again** and, if that fails, the steps
  to delete the files yourself.
- **Export** saves one JSON file with the stored figures, the stored names if there are any, and your
  answers. The project key is not in it. Session Insights cannot protect a saved file.
- **Project key.** If the key is missing, **Start a new project key** makes a new one. Rows stored after
  it are not linked by project to the rows stored before.

After you switch usage history off and on again, everything that the transcripts still hold is stored
again, also what you cleared earlier.

### The Trends page

**Trends** in the sidebar (G then T) shows weekly figures from the stored usage history: tokens by type,
models, sessions, tool calls and failures, hook runs and failures, skills and subagents and the harness in
effect. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup
or a plugin asks for it. The hook figures count recorded runs. They do not show how often a hook blocked an
action or stopped the turn, and Claude Code may not record every run.
Choose a source, a project and a range of 4 weeks, 12 weeks or all stored weeks. Usage by name is not a
weekly figure: it shows one total per name over the selected range. Each card has an info
button, and **Figures per week** under a chart holds the same figures as a table. Names show only with the
second permission. While usage history is off, the page says so and links to **Settings**. After a Clear
that did not finish it shows no figures and offers **Try again**.

### When storing is paused

Storing pauses when Session Insights cannot tell that a session folder it reads is yours and you have not
confirmed it, for example after a folder or its setting changed. **Home**
shows **Storing usage history is paused** with **Open Settings**. Nothing new is stored and the pause
deletes nothing. On the card:

- If the folders can be checked, choose **Resume**, read the text again and confirm the folders.
- If a folder cannot be checked, the card says what a folder needs for that. Change the folder or the
  setting and start Session Insights again.
- **Clear** and switching off work during a pause.

### When the record of your permission is lost

Your answers are kept in `consents.json` in the data folder. Session Insights can lose that record when the
file is deleted or damaged. It puts a damaged file aside as `consents.unreadable-<time>.json`.

A file that cannot be opened (another program holds it, or your account is not allowed to read it) or that a
newer version of Session Insights wrote is not lost and is left as it is. Your earlier answers count again once
the file can be read, or after you update. Until then nothing new is stored, no question is asked and no answer
can be saved. **Home** and the **Usage history** card say which of the two it is. **Clear** deletes the stored
history and names; it does not withdraw your permission.

If a withdrawal cannot be saved, Session Insights stores nothing new of that kind until it restarts, deletes
nothing and says so. Withdraw again to save it. Until you have done that, storing goes on after a restart.

While usage history or names are still stored and there is no record of your permission for them,
**Home** shows a warning with **Open Settings**, and the **Usage history** card shows the same with the
choices. Both say what happened: the file is missing, cannot be read or holds no permission for what is
stored.
Nothing new is stored and nothing is deleted until you choose, and the warning stays. A **Clear** that you
had already confirmed and that was interrupted is still finished at the next start.

- **Remove stored data** (or **Remove stored names**) deletes it after a confirmation. For usage history
  this also deletes the names, the project key, the codes of confirmed session folders and their key, a
  consent file that cannot be read and those that were put aside. It does not delete copies you saved or
  backups.
- **Give permission** shows the text first, with **Keep** and **Cancel**. After a permission for
  usage history, stored names have their own warning until you choose about them too.
- **Restore the file** shows the steps: close Session Insights, rename the newest file that was put aside
  to `consents.json` (or put back your own backup under that name), and start Session Insights again. If
  the file still cannot be read, the warning comes back and nothing is deleted. A restored file is your
  earlier answer: if it records that you withdrew your permission, the data is deleted at the start. If a
  `consents.json` that can be read exists already, it holds your later answers, and replacing it loses
  them.
- If a damaged `consents.json` is still there, move it to another folder before you put another file in its
  place.

### Where the files are and who can read them

The history is in the `snapshots` folder of the data folder, and the record of your answers is the file
`consents.json` next to it. The files are plain readable text.

If a file of yours in the `snapshots` folder has one of the app's own file names, and its content shows
that the app did not write it, Session Insights renames it in the same folder when it needs that name,
for example to `index.not-from-session-insights.json`. It leaves the content as it is and shows no
message. A damaged or empty file with such a name counts as the app's own and can be overwritten or
deleted.

- **Sync and backup programs.** A program that copies the data folder also copies these files. **Clear**,
  switching off and uninstalling do not remove those copies; remove them in that program.
- **Managed computers.** On a computer that your employer or someone else manages, administrators and
  backup tools can usually read the files. **Clear** and withdrawing do not reach backups.

### When a file cannot be read: excluded-sessions.json

`excluded-sessions.json` in the data folder lists the sessions that Session Insights made itself for reports and
analyses, so that they are never listed or counted. If the file is damaged or cannot be read, Session Insights
leaves it as it is and deletes nothing. Until it can be read, usage history is not updated, and a Copilot report
or a Copilot skill analysis does not start.

Repair the file (it is a list of session ids in JSON) or remove it. Close a program that holds it open. You do
not need to restart Session Insights. **Removing it can let a few of the app's own older sessions into the
usage history**, because the app can no longer tell that it made them.

### Deleting the files yourself

Use this when a Clear does not finish.

1. Close programs that may have the files open, such as an editor. Pause your sync or backup program.
   Close a second Session Insights.
2. Open the `snapshots` folder in the data folder of Session Insights.
3. **Delete only the app's own files:** `index.json`, `write-pending.json`, `replace-pending.json` and
   files named by year and month, such as `2026-01.jsonl`. In the `names` folder inside it, delete only
   the files named by year and month. Also delete any of these that ends in `.tmp`, and `salt.json.tmp`
   and `cleared.json.tmp`.
4. **Keep `cleared.json` and `salt.json`**, and keep the folder itself. `cleared.json` makes sure that
   what you cleared does not come back. `salt.json` keeps the history of a project together. If one of
   the two is not there, go on. Leave every other file and folder alone, also a file you made or put
   there yourself under one of these names. Leave the files outside this folder alone, and empty the
   Recycle Bin.
5. Choose **Try again** in **Settings**. That finishes the Clear, and also clears usage since your last
   try. Restarting Session Insights finishes it too, and keeps that usage.

## Using Session Insights at work

Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a
team, and it sends the files of your usage history to nobody. A report or analysis that you start gives
session data to your own AI tool; see [Reports](#reports), [Evolve](#evolve-find-skill-opportunities) and the
table of what is sent in the [README](../README.md). Session Insights is not meant for collecting this data from
employees centrally.

If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own
processing of personal data. That is the employer's responsibility and likely needs its own data
protection impact assessment (DPIA). On a managed computer, administrators and backup tools can usually
read the files.

## Consent text history

Each change of a consent text is listed here with its class (material: you are asked again; editorial: you
are not) and the reason.

| Text | Version | Class | Reason | Date |
|---|---|---|---|---|
| Usage history, with the box about your session folders | 1 | Initial | Initial text | First shown in 1.12.0 |
| Names of subagents, skills and plugins | 1 | Initial | Initial text | First shown in 1.12.0 |

## Windows notifications

Session Insights can show a Windows notification (a toast) when a session needs you. The notifications are off until you turn them on. The tray icon shows them, so they need the installed app with its tray icon running. Today the only notification you can raise yourself is the test notification below: the features that raise real ones, the disk watcher (#349) and the waiting-session alert (#408), are separate work.

### What a notification shows

A notification shows exactly three things: the project label, the session source (Claude or Copilot) and a fixed line of text. It never shows a session title, a prompt, a transcript, a file path or a token. A session title can come from the first prompt of a session, which is why it is left out. Nothing leaves your machine for this: the tray asks your own local server, and no push service or other host is involved. Like the rest of the app, it reads only your own sessions (see [Your prompts are your business](../README.md#your-prompts-are-your-business) and [ADR-0017](adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md); the design is in [ADR-0022](adr/0022-show-toasts-from-the-tray-and-open-them-through-a-per-user-protocol-handler.md)).

Clicking a notification opens the matching page of the dashboard (`sessions`, `settings`, `changelog` or one session). The notification itself carries no token: the click goes to a small launcher that Setup installs, which reads the token at that moment and opens the page. The tray checks for new notifications about every 15 seconds while the server runs, so one can arrive up to about 15 seconds late. While the tray is running, it removes a notification when its incident ends, and when you turn notifications off it clears all of Session Insights' notifications, older ones included. After a tray restart, an incident that is still open is shown again and replaces its old notification, and the tray then tracks it and removes it when the incident ends. Only what happened while the tray was not running is missed: a notification whose incident ended then, and all notifications when you turned notifications off then, stay until Windows restarts or you clear them in the Action Center.

### Turning them on

Open **Settings** and use the **Windows notifications** switch in the **Notifications** card. It is off by default. Below the switch the card shows what Windows says about notifications from Session Insights, and it refreshes by itself every 30 seconds while it is open. Your choice is kept in `notifications.json` in the data folder; the file holds that one switch and nothing else.

To check that it works, right-click the tray icon and choose **Show a test notification**. It is a testing aid: the item appears only in preview builds (a version ending in `-preview`) and in installs from a source checkout, never in a stable release. It shows a fixed text, a click opens the settings page, and it works with the switch off too. If Session Insights is not registered for notifications (see below), the tray says so in a balloon instead of showing it.

### Setup registers the notifications; updates do not

Notifications need what only `SessionInsights-Setup.exe` sets up, for your Windows account only (no admin rights):

- the `session-insights:` link type, pointing at the launcher `SessionInsights.Open.exe` in the app folder, and the name **Session Insights** that browsers show for it;
- an application id on the Start Menu shortcut, so Windows attributes the notifications to Session Insights.

An update from inside the app (the tray's **Update to vX.Y.Z**) does not register these, so an install that was only updated shows no notifications. Run `SessionInsights-Setup.exe` again once; your data and settings are kept. An install from a source checkout does not register them either, so it shows none. If another program already owns the `session-insights:` link type for your account, Setup tells you and registers Session Insights as the handler for your account.

Session Insights never asks your browser to open an app, and no page it serves links to a `session-insights:` address. If a web page asks your browser to open Session Insights, cancel it, and never tick **Always allow**.

### What Windows keeps and shows

Windows decides where and for how long a notification stays. Notifications can stay in the Action Center, and they can show the project label on a shared screen and, on some Windows builds, on the lock screen. Session Insights does not control this, and some Windows builds have a setting for it. Each notification is also set to expire when Windows restarts. While the tray is running, Session Insights removes its own notifications when the incident ends and when you turn notifications off, and uninstall clears them too. What stays behind is a notification whose incident ended while the tray was not running, and every notification if you turned notifications off while the tray was not running; they stay until Windows restarts or you clear them in the Action Center. Session Insights cannot know how long Windows keeps one you did not dismiss. Because a notification holds only a project label, the source and fixed text, what stays behind is limited to that.

### Privacy

- Own sessions only: the tray polls your own server, and notifications come only from your own sessions.
- Data minimisation: the three things above and nothing else. The incident id is not shown; it only keeps a repeat from stacking up.
- Stored by the app: the switch in `notifications.json`, and a status file `notifications-state.json` that the tray writes. The status file holds only the Windows state of the notifications (for example allowed, turned off, or not registered) and is how the settings page knows it. Neither file holds a session, a label or a token. The tray's list of notifications it already showed lives in memory only.
- Deletion: uninstalling removes both files, also from a data folder you configured (see [What is stored, and for how long](../README.md#what-is-stored-and-for-how-long)). Uninstall also clears the notifications from the Action Center, removes the link type, the launcher's name and Windows' own per-app notification entry for Session Insights.

### If notifications do not appear

The **Notifications** card in Settings shows the Windows state that the tray reported. It shows a warning when the switch is on and Windows blocks the notifications.

| The card says | What it means and what to do |
|---|---|
| Windows allows notifications from Session Insights | Nothing to change in Windows. Check that the switch is on and the tray icon is running. |
| Windows has notifications turned off for Session Insights | In Windows Settings, open System, then Notifications, and turn on Session Insights. |
| Windows has notifications turned off for your account | In Windows Settings, open System, then Notifications, and turn notifications on. |
| Your organisation's Windows policy turns notifications off | Session Insights cannot change this. Ask your administrator. |
| The app's own registration turns notifications off | Run Setup again to repair the registration. If this stays, report it on the project's issue tracker. |
| Session Insights is not registered for notifications on this PC | Run Setup again. An update from inside the app does not register it. |
| Windows status not read yet | The tray icon reports the state. If the tray icon is not there, start Session Insights from the Start menu. The card updates by itself. |

Do Not Disturb holds back the pop-up, and the notification then waits in the Action Center. If a click on a notification does nothing, run Setup again: the link type is registered per Windows account by Setup only, and an update from inside the app does not restore it.

## Troubleshooting

- **Nothing opens after an install or update.** The first start can take up to three minutes. Open Session Insights once from the Start Menu or the tray icon and wait; every extra click opens one more tab.
- **"Open Session Insights from the Start Menu or the tray icon".** The dashboard was opened from a bookmark or a hand-typed address. Do what it says: the launchers hand the dashboard its access token.
- **"Session Insights was copied but could not be registered to start at logon".** Run `SessionInsights-Setup.exe` again.
- **An update is refused.** The tray or the dashboard says why. If it says the verifier is missing or cannot start, run the latest `SessionInsights-Setup.exe` once. If the release is not ready yet, try again later. If it says the requested version is no longer the latest, a newer release came out after the last check: wait 15 minutes, choose **Check for updates** in the tray menu, then update again. See [verify a release](#verify-a-release).
- **The Claude allowance stays empty, or Home warns about the status line.** Check the `statusLine` command from the [README](../README.md#set-up-the-claude-allowance).
- **A script in the current folder is not found in a session opened with Continue in CLI.** When Copilot CLI or Claude Code is installed through npm, commands that run in Command Prompt inside that session are looked up on your `PATH` only. Write `.\` in front of the name, for example `.\build.cmd`.

### Changelog

Open **Changelog** from **Settings** or the command palette (<kbd>Ctrl</kbd>+<kbd>K</kbd>), or choose **Open changelog** from the tray context menu. The in-app `/changelog` page bundles the repository's `CHANGELOG.md` at build time, so release history is available offline and matches the installed build. It does not fetch newer release notes from GitHub; updating the app updates the bundled history.

The first time you open the dashboard after an update, it also shows a short note with what is new in that release, taken from the same changelog: a few features and fixes, with the rest counted, and **Open the changelog** for the full list. If you skipped versions, it covers everything since the last one you saw. It appears once per version in this browser and does not come back after you close it. The first time it runs in a browser it only remembers the version and shows nothing, and it stays closed after going back to an older version, on a preview build and on the Changelog page. If another dialog is open it waits until that one is closed. The Changelog page always has the full history.

### Application log

Open **Settings** and choose **Application log**, or find it in the command palette, to view the latest backend log file. Use **Refresh** after reproducing an issue and **Copy log** to copy the displayed diagnostics. The viewer shows at most the last 256 KiB of the latest `session-insights-*.log` file under `%LOCALAPPDATA%\SessionInsights\logs` (or the configured data root); older logs remain on disk. Logs can include local paths and session identifiers, so review them before sharing. Windows can keep what you copy in its clipboard history, or sync it to your other devices, when you have switched that on.

If GitHub's unauthenticated API rate limit is reached, wait for it to reset before checking again; the 15-minute minimum between checks keeps this rare. This does not make the locally installed version unavailable. On older releases, dismiss all update error dialogs before retrying: those dialogs can keep the update lock held even after rollback has finished.
