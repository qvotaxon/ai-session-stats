# ai-session-stats
A tool for visualizing ai sessions, their tool calls and other relevant performance metrics

Contributing, including the protocol for AI agents: see [CONTRIBUTING.md](CONTRIBUTING.md).

## Ground rules

These are requirements of the app, not preferences. They apply to every feature, dependency, export and integration. The reasoning is in [ADR-0017](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md).

- **Always fully compliant with the GDPR (in Dutch: AVG; same regulation).** ai-session-stats always complies fully with the GDPR. In practice: data minimisation, purpose limitation, a lawful basis, storage limitation, transparency, and data subject rights (access, deletion, portability) for any personal data the app touches. This is a non-negotiable requirement, not a preference. A change that cannot meet this is not shipped. The owner's answer settles scope questions, never GDPR compliance.
- **Own sessions only.** ai-session-stats reads and analyses only the transcripts of the user running it, from their own account. Never add code, features, docs or examples that read, collect, upload, aggregate or compare other people's session transcripts (colleagues, team members, other users), even as an option or behind a flag. A request that needs this is a stop-and-ask: it raises GDPR and works council questions that must be settled first.

## Evolve: find skill opportunities

Open **Evolve** to analyze one session or all Copilot and Claude CLI sessions recorded in the
same project folder. Optional start and end times filter individual requests, so a resumed
session can contribute requests even if it started before the range.

Evolve finds recurring patterns in actual requests and asks the selected, locally installed
Claude Code or GitHub Copilot CLI to draft reusable skill instructions. Analysis does not run
until you explicitly consent. The selected CLI may send those requests to the AI provider it is
configured to use, which Session Insights does not check; Session Insights itself does not call an AI web API. Requests are held in memory for
local analysis and are never returned by the Session Insights API. The CLI may retain its own
session history. Evolve does not create or install skill files.

## Dashboard and MSDC harness health

The home page shows three recently active sessions, all-history usage totals, recent activity,
and a preview of harness health. **Sessions** now lives at `/sessions`; session-detail URLs are
unchanged. **Harness** (`/harness`) shows local installed-plugin inventories, observed harness
versions, supporting sessions, and attributed tool/hook failure rates.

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
`docs/api-contract.md` for attribution rules and supported CLI metadata shapes.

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
`CLAUDE_CONFIG_DIR` is set, add the setting to that directory's `settings.json` instead.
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
depth, not a vulnerability fix: same-user compromise is out of scope (see `SECURITY.md`). An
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

## Installing

Download `SessionInsights-Setup.exe` from the [latest release](https://github.com/qvotaxon/ai-session-stats/releases/latest) and run it. No admin rights or .NET install are needed. It installs to `%LOCALAPPDATA%\SessionInsights\app`, starts the server and tray icon at every logon, and offers to open the dashboard. The Start Menu shortcut and the installer's **Open Session Insights** option wait for the server, then open the dashboard. On the first start after an install or update nothing may appear for up to about three minutes; give it that time, because each extra click opens one more dashboard tab once the server answers. If the server does not answer in that time, they show a local startup page. The tray icon opens the dashboard too (the startup page while the server is down). If the startup page ends on "Open Session Insights from the Start Menu or the tray icon", do exactly that once the server runs. If the server stays unavailable, check that Session Insights is running. The installer is not code-signed yet, so Windows SmartScreen may warn: choose **More info**, then **Run anyway**. Uninstall from Windows **Installed apps**: it removes everything, including the scheduled tasks, tray icon, Start Menu shortcut and all data (token, reports, logs) under `%LOCALAPPDATA%\SessionInsights`. **Quit Session Insights** in the tray menu stops the server and the tray icon; the Start Menu shortcut starts them again.

For a first install that is checked before it runs, use the verifying install script below instead of running the installer you downloaded.

Updates are applied by the tray, not by the installer, so you only need Setup once, with one exception: an install that was only updated to the version that adds [Windows notifications](#windows-notifications) needs Setup run again to register them. Setup also installs a pinned GitHub CLI and the Sigstore trusted root to `%LOCALAPPDATA%\SessionInsights\tools`, outside the app folder; the tray uses them to verify updates (see [Verify a release](#verify-a-release)). The GitHub CLI is MIT licensed; its licence is in `THIRD-PARTY-NOTICES.md`.

### Verified install

`scripts/install.ps1` downloads the installer, checks where it came from, and only then runs it. It needs no `gh` and no login on the machine. It downloads a pinned GitHub CLI to a temporary folder (checking its SHA-256 against a constant in the script), downloads `SessionInsights-Setup.exe` and its attestation bundle `SessionInsights-Setup.exe.sigstore.json` for a stable release, resolves the commit of that release's tag, and runs `gh attestation verify` with the repository, the packaging workflow as signer, no self-hosted runners, the bundle, and that commit. That `gh` is run by its absolute path from the temporary folder, never one found on `PATH`, with its own configuration, cache and state folders inside that folder and without the environment variables that select another GitHub host, repository or token; proxy settings and the rest of the environment are passed on, so a corporate proxy keeps working. If anything fails it stops before Setup starts. The temporary files are removed when it finishes, on a best-effort basis: it retries, and names the folder if something could not be removed. It is hosted in this repository and fetched from GitHub, like the installer and the updater.

Download it, read it, then run it:

```powershell
Invoke-WebRequest -Uri https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 -OutFile install.ps1
# read install.ps1 first, then:
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

`-Version 1.6.0` installs a specific stable release; without it the latest stable release is used. A one-line form exists, `irm https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 | iex`, but it runs remote code you have not read, so prefer the form above. Run that way, the script's functions and variables stay in your PowerShell session afterwards (it does not change your error or progress preferences), and on older Windows PowerShell it adds TLS 1.2 to the session's security protocols.

What the script verifies: the installer was built by this repository's packaging workflow on a GitHub-hosted runner, from the commit of the release you asked for, and matches its attestation. What it does not: that the code is harmless, or that the repository, its workflows or its maintainers' accounts are uncompromised; the installer is not code-signed. It does not mark the downloaded file as coming from the internet, as a browser download would. It needs `github.com`, `api.github.com`, `tuf-repo-cdn.sigstore.dev` and `tuf-repo.github.com`, and GitHub's unauthenticated API limit of 60 requests per hour is enough for it. It refuses a release that publishes no installer bundle, so it works for releases from the first one that carries the bundle (release 1.5.0 and earlier have none); for those, and as an alternative to the script, download `SessionInsights-Setup.exe` directly or verify it by hand as described under [Verify a release](#verify-a-release).

The web server starts before report history is restored and sessions are indexed. Opening
http://127.0.0.1:5180 (or http://localhost:5180) directly, from a bookmark or in a tab you open by hand, shows
"Open Session Insights from the Start Menu or the tray icon": open the dashboard from the
Start Menu shortcut or the tray icon instead. After an update, tabs that are already open
need to be reopened the same way. As with any local website, the address cannot respond
before the server process starts listening; the installed launch paths cover that earlier
gap with their local startup page. A source install has no Start Menu shortcut: add the tray
icon with `scripts\install-tray.ps1` (or `scripts\update.ps1 -Tray`) and open the dashboard
from it.

## Continuous integration

`.github/workflows/ci.yml` runs on pull requests and pushes to `main` with read-only permissions.

- `backend` (Windows): .NET build and test of `SessionInsights.slnx`.
- `frontend` (Ubuntu): install, lint, format check (Prettier), test and build of `apps/frontend`.
- `scripts` (Windows): the three PowerShell tests in `scripts/tests` and the Node startup-page test.

The format check compares against LF line endings. The root `.gitattributes` (`* text=auto eol=lf`) makes git store and write LF for every text file in the repository, also on Windows with `core.autocrlf=true` (see [ADR-0020](docs/adr/0020-enforce-lf-line-endings-repo-wide-with-a-root-gitattributes.md)). A fresh clone or worktree gets LF files directly. An existing checkout keeps its CRLF working files until refreshed, either by re-cloning or, with a clean working tree, by running `git rm -r -q --cached .` and then `git reset --hard`. Warning: `git reset --hard` discards uncommitted changes to tracked files, so commit or stash them first; untracked files survive.

A branch started before this rule landed needs one refresh of its own: run `git fetch origin` and `git merge origin/main`, adding `-X renormalize` only if the branch edited a file that the renormalisation changed. Then run `git add --renormalize .` and commit what it changes as a separate commit, because git does not convert a file that the branch itself committed with CRLF.

The release workflows still run their own `release-validation`.

## Windows releases and updates

Releases use [release-please](https://github.com/googleapis/release-please) and [Conventional Commits](https://www.conventionalcommits.org/) on `main`: `fix:`, `perf:`, `deps:` and `revert:` bump the patch version (`deps:` is listed under "Dependencies"), `feat:` the minor version, and `!` / `BREAKING CHANGE:` a breaking bump (minor while below 1.0.0); other types (`chore:`, `docs:`, ...) do not release. After owner approval, merges open or update a release PR that updates `CHANGELOG.md` and `version.txt`; merging that PR tags `vX.Y.Z` and creates a draft GitHub Release, also after approval. Read-only build jobs produce `SessionInsights-win-x64.zip` and its `.sha256` file, then build `SessionInsights-Setup.exe` (Inno Setup, `scripts/installer`) from that zip. A separate owner-approved publishing job uploads all four assets and publishes the release; it never checks out or executes application code. If validation, build, or upload fails, the stable release remains a draft; rerun the failed workflow jobs to complete it. The archive includes the self-contained Windows x64 application, frontend, and installation/update scripts. It does not require the .NET runtime or SDK on the target machine. Releases are framework-independent; prereleases are not offered to the tray updater.

### Release authorization setup

Before enabling releases, create an environment named `release` in **Settings > Environments**. Set **Required reviewers** to only `qvotaxon`, leave **Prevent self-review** unchecked (the owner must be able to approve their own runs), and disable **Allow administrators to bypass configured protection rules**. The workflow checks these settings and fails closed if they are missing or changed. Both release-please and publication require approval; build and installer jobs have no release-write permissions. Release actions are commit-pinned, release-please runs from `scripts/release-please.mjs` at the exact version in the root `package.json` (installed from the lockfile), and Inno Setup is downloaded at a fixed version and checked against a pinned SHA-256 before installation.

Only events originally triggered by `qvotaxon` and reruns initiated by that account enter release automation. A push, PR update, or tag alone does not authorize publication. Bot-triggered release PR events are not authorized; approve the preview run started by the owner's push instead.

Keep `qvotaxon` as the sole account with repository write/admin access, audit installed GitHub Apps and tokens with write access, and protect the account with strong MFA. Environment approval protects these workflows, not every possible API write: another writer could publish directly or add a different workflow, and an administrator could change the protections. In **Settings > Rules > Rulesets**, protect `main` against deletion/force-pushes and restrict updates to the owner-controlled administration role. Never grant other accounts that bypass role. Repository-level settings must be configured separately from these workflow files.

If `RELEASE_PLEASE_TOKEN` is used, prefer a narrowly scoped token stored as a `release` environment secret rather than a repository-wide secret. It only needs access to this repository's contents and pull requests; the default workflow token is sufficient otherwise.

### Publisher signing

Releases are still unsigned. Authenticode signing requires a trusted code-signing certificate or signing service and credentials configured separately. Signing should cover the installer (including its uninstaller), application executables, and shipped PowerShell scripts before packaging and checksum generation. The updater verifies the release archive's build provenance attestation before installing it (see **Verify a release**), in addition to the SHA-256 checksum; neither replaces Authenticode signing, which independently authenticates the publisher to Windows and SmartScreen. Adding updater Authenticode verification requires an explicit publisher trust policy. Signing does not guarantee that browser or SmartScreen reputation warnings disappear immediately.

### Verify a release

Stable release assets carry a signed [build provenance attestation](https://docs.github.com/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (Sigstore) that records the repository, commit, workflow and runner that produced each artifact, plus an attested SPDX SBOM for the archive. Verify a downloaded asset with the [GitHub CLI](https://cli.github.com/):

```sh
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners
```

`--repo` alone accepts any workflow in this repository. `--signer-workflow` pins the check to the packaging workflow that signs releases, and `--deny-self-hosted-runners` rejects builds from self-hosted runners. To also tie an asset to its release, add `--source-digest <commit of the release tag>` and `--source-ref refs/heads/main`.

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

Installs that predate the tools have no verifier. Their first update after this change is started by the older updater already on the machine, which cannot verify it and accepts it on its SHA-256 checksum as before; it runs the new install script, which installs the tools, and the update after that is the first one that is verified. If an install still has no verifier (for example the tools could not be copied), the update is refused with "The provenance verifier is not installed with this copy of Session Insights" and the fix is to run the latest `SessionInsights-Setup.exe` once. If a release has not finished publishing its provenance bundle, the tray reports "The latest release is not ready for update yet. Try again later." and does not offer the update; if the update is started anyway, the updater stops with "The release is missing its application archive, SHA-256 checksum or build provenance bundle. Try again later." In both cases wait for the release to finish publishing and try again. If the installed verifier cannot be started (for example a damaged file), the update is refused with a message that says to run the latest `SessionInsights-Setup.exe` once to reinstall it. The tools include the `gh` licence (MIT, see `THIRD-PARTY-NOTICES.md`). The pinned `gh` version and hash are in `scripts/tools/gh-pin.json`; `CONTRIBUTING.md` says how to bump them.

### Manual preview installs

Owner-authorized release-please PR creation or updates also build a preview release tagged `vX.Y.Z-preview.N`, using the upcoming version from the PR's `.release-please-manifest.json` and a run number `N` that makes every tag unique. After owner approval it appears in GitHub Releases marked **Pre-release**, never as the latest stable release. Every update to the PR publishes a new preview with its own tag; a published preview is never changed or replaced (releases can be immutable, and an immutable release's tag and assets cannot be changed), so earlier previews of the same version remain available. The installed application still reports `X.Y.Z-preview`. Publication waits for the archive, installer, checksums, and approval. A changed or closed PR causes publication to fail rather than publish an obsolete preview. This also works when release-please uses the default `GITHUB_TOKEN`, which does not trigger other workflows through its PR events. To tidy up superseded previews, delete them with `gh release delete vX.Y.Z-preview.N --cleanup-tag`; nothing deletes them automatically. Deleting a release in the GitHub web interface leaves its tag behind, so use `--cleanup-tag` if the tag should go too. A deleted immutable release's tag name cannot be reused, which is harmless because every preview has a new number.

To try it, open GitHub Releases, select the preview, and manually download and run `SessionInsights-Setup.exe`. It replaces any existing installation in the same folder (no side-by-side install), preserving your data. Preview builds are never offered by **Check for updates**, on either stable or preview installations. An installed preview can update through the tray to the matching stable version or a newer stable version; it will not downgrade to an older stable version. To replace a preview with an older stable version, manually run that stable release's installer.

### Stable updates

After installing a release and registering the tray icon, the tray checks for a stable update when it starts and every four hours. Use **Check for updates** to check on demand, then **Update to vX.Y.Z** to apply it. The updater downloads only assets attached to this repository's HTTPS releases, verifies the archive SHA-256 and its build provenance before extraction, and performs the file swap in a detached process. Provenance is mandatory: the updater verifies the archive with the installed `gh attestation verify` against the attestation bundle published alongside the release, and refuses the update, leaving the current install untouched, if the verifier is missing, unresponsive or cannot start, if the release has no bundle, or if the verification fails (see [Verify a release](#verify-a-release)). The previous application folder is kept as a backup; user data under `%LOCALAPPDATA%\SessionInsights` remains outside the app folder. If the new server does not pass its health check within 180 seconds, the updater restores the previous app and scheduled tasks. Update status and failures are shown in a tray balloon or dialog and recorded in `update.log`.

Developers updating from a source checkout should continue to use `scripts/update.ps1`.

## Windows notifications

Session Insights can show a Windows notification (a toast) when a session needs you. The notifications are off until you turn them on. The tray icon shows them, so they need the installed app with its tray icon running. Today the only notification you can raise yourself is the test notification below: the features that raise real ones, the disk watcher (#349) and the waiting-session alert (#408), are separate work.

### What a notification shows

A notification shows exactly three things: the project label, the session source (Claude or Copilot) and a fixed line of text. It never shows a session title, a prompt, a transcript, a file path or a token. A session title can come from the first prompt of a session, which is why it is left out. Nothing leaves your machine for this: the tray asks your own local server, and no push service or other host is involved. Like the rest of the app, it reads only your own sessions (see the [ground rules](#ground-rules) and [ADR-0017](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md); the design is in [ADR-0022](docs/adr/0022-show-toasts-from-the-tray-and-open-them-through-a-per-user-protocol-handler.md)).

Clicking a notification opens the matching page of the dashboard (`sessions`, `settings`, `changelog` or one session). The notification itself carries no token: the click goes to a small launcher that Setup installs, which reads the token at that moment and opens the page. The tray checks for new notifications about every 15 seconds while the server runs, so one can arrive up to about 15 seconds late. While the tray is running, it removes a notification when its incident ends, and when you turn notifications off it clears all of Session Insights' notifications, older ones included. After a tray restart, an incident that is still open is shown again and replaces its old notification, and the tray then tracks it and removes it when the incident ends. Only what happened while the tray was not running is missed: a notification whose incident ended then, and all notifications when you turned notifications off then, stay until Windows restarts or you clear them in the Action Center.

### Turning them on

Open **Settings** and use the **Windows notifications** switch in the **Notifications** card. It is off by default. Below the switch the card shows what Windows says about notifications from Session Insights, and it refreshes by itself every 30 seconds while it is open. Your choice is kept in `notifications.json` in the data folder; the file holds that one switch and nothing else.

To check that it works, right-click the tray icon and choose **Show a test notification**. It shows a fixed text, a click opens the settings page, and it works with the switch off too. If Session Insights is not registered for notifications (see below), the tray says so in a balloon instead of showing it.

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
- Deletion: uninstalling removes the data folder with both files (see [Installing](#installing)). Uninstall also clears the notifications from the Action Center, removes the link type, the launcher's name and Windows' own per-app notification entry for Session Insights.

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

## Changelog

Open **Changelog** from Settings or the header **Options** menu, or choose **Open changelog** from the tray context menu. The in-app `/changelog` page bundles the repository's `CHANGELOG.md` at build time, so release history is available offline and matches the installed build. It does not fetch newer release notes from GitHub; updating the app updates the bundled history.

## Debugging

Open the header **Options** menu (gear icon) and choose **Application Log** to view the latest backend log file. Use **Refresh** after reproducing an issue and **Copy log** to copy the displayed diagnostics. The viewer shows at most the last 256 KiB of the latest `session-insights-*.log` file under `%LOCALAPPDATA%\SessionInsights\logs` (or the configured data root); older logs remain on disk. Logs can include local paths and session identifiers, so review them before sharing.

If GitHub's unauthenticated API rate limit is reached, wait for it to reset before checking again. This does not make the locally installed version unavailable. On older releases, dismiss all update error dialogs before retrying: those dialogs can keep the update lock held even after rollback has finished.
