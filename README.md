# Session Insights

**Your AI agent says it's done. Session Insights shows you the receipts.**

[![Latest release](https://img.shields.io/github/v/release/qvotaxon/ai-session-stats)](https://github.com/qvotaxon/ai-session-stats/releases/latest)
[![SLSA Build Level 3](https://slsa.dev/images/gh-badge-level3.svg)](#check-what-you-install)
[![Licence: Apache-2.0](https://img.shields.io/github/license/qvotaxon/ai-session-stats)](LICENSE)

SLSA Build Level 3 is about the update archive from version 1.13.0, and it is [our own assessment](#check-what-you-install).

You asked for a one-line fix. Forty minutes, three subagents and a heroic number of tokens later, you got one. What happened in there?

Session Insights is a Windows dashboard that answers that for your **Claude Code** and **GitHub Copilot CLI** sessions. It reads the session files those tools already keep and turns them into something you'd want to look at.

It has no account, no cloud and no telemetry. [Your prompts are your business](#your-prompts-are-your-business).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/home-dark.png">
  <img src="docs/images/home-light.png" alt="The Home page of Session Insights: recently active sessions, usage totals and the Claude allowance">
</picture>

[What you get](#what-you-get) · [Privacy](#your-prompts-are-your-business) · [Install](#install-it) · [Check what you install](#check-what-you-install) · [Security](#security) · [What's next](#whats-next)

## What you get

| | |
|---|---|
| **Home** | What needs your attention now: recent sessions, usage totals, and a warning when a figure crosses its [threshold](docs/metrics.md). |
| **Sessions** | Tokens, models, tool calls, hooks, blocked actions, subagents and a timeline for every session. See which tools ran longest, and which kept failing. |
| **Continue in CLI** | Found the session you were looking for? Reopen it in your terminal with one click. |
| **Open in Desktop** | Rather work in the Claude desktop app? Open a Claude Code session there instead. Needs a Claude subscription. |
| **Reports** | Have your own CLI write up a session in Markdown, ready to download. |
| **Evolve** | Typed the same request for the fifth time this week? Evolve spots the pattern and drafts a reusable skill. It never installs one for you. |
| **Claude allowance** | How much of your 5-hour and 7-day limits is left, before you find out the hard way. Needs a [one-time setup](#set-up-the-claude-allowance). |
| **Harness health** | For MSDC harness users: which version you run, how it behaves, and whether there's an update. Info dialogs explain how version usage is worked out. |

| New in 1.10 to 1.12 | |
|---|---|
| **Trends** | Week by week: tokens, models, sessions, tool calls and failures, hook runs, and how often skills and subagents are used, with a second permission also by name. Only with your permission, from a [usage history](#usage-history-only-if-you-say-yes) that outlives the CLIs' own transcripts. |
| **Updates from the dashboard** | Home tells you when a new version is out and links to **Settings**, where you can update. The tray icon's menu offers it too. After an update, a short note shows what changed. |
| **Who said no** | For Copilot sessions, permission denials are split by who decided: a person, automatically, or not recorded. |

Press <kbd>Ctrl</kbd>+<kbd>K</kbd> for the command palette: pages, sessions and actions in one search box.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/trends-dark.png">
  <img src="docs/images/trends-light.png" alt="The Trends page, filtered to Claude: weekly charts of tokens, models, sessions, tool calls, hook runs, skills and subagents and the harness in effect, and usage by skill and subagent name">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/sessions-dark.png">
  <img src="docs/images/sessions-light.png" alt="The Sessions list, with a filter for all sources, Copilot or Claude">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/session-header-dark.png">
  <img src="docs/images/session-header-light.png" alt="The header of a session with the buttons Continue in CLI, Open in Desktop and Find skill opportunities">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/evolve-dark.png">
  <img src="docs/images/evolve-light.png" alt="Evolve after an analysis, with a suggested skill and the sessions it came from">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/harness-dark.png">
  <img src="docs/images/harness-light.png" alt="The Harness page: the installed harness versions and the versions seen in your sessions, with their usage and tool and hook failure rates">
</picture>

The numbers try to be honest. Each figure on Home, Trends and Harness is [defined](docs/metrics.md), you're only compared with yourself, and if something can't be known, it says so instead of guessing.

## Your prompts are your business

A tool that reads your AI sessions deserves some suspicion. Here is the short version:

- **Browsing your sessions makes no AI calls.** The dashboard runs on your computer.
- **Your prompts go to AI only when you ask.** Reports and Evolve do that, through the CLI you already use. There is no Session Insights server for them to pass through.
- **Nobody else is in it.** Session Insights is made to read your own sessions, not those of colleagues. There is no manager view, and [no setting to create one](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md). A session folder you set yourself that isn't your own stops the app from starting (one set in a Session Insights option must also be inside your Windows user folder), and a link inside a session folder that leads to a network location or to someone else's folder isn't followed. Sessions in a default folder that Session Insights can't tell is yours are still listed, but usage history isn't stored unless you confirm that the folder holds only your own sessions.
- **It helps you and never judges you.** Session Insights describes your sessions, your repositories and your setup. It gives no score, rank or target for you, and has no report to print or share ([ADR-0029](docs/adr/0029-session-insights-helps-the-developer-and-never-evaluates-them.md)).
- **It's for your own use.** Session Insights is made for your own voluntary use. If your employer or a customer asks you to install it, to share its figures or to send an export, that is their processing, not the app's, and it needs its own legal basis. On a computer that your employer manages, its administrators and backup tools can usually read the files Session Insights keeps. More in [Using Session Insights at work](docs/user-guide.md#using-session-insights-at-work).

```mermaid
flowchart LR
    subgraph pc["Session Insights and your session files"]
        files["Claude Code and<br/>Copilot CLI session files"] --> app["Session Insights"]
        app --> dash["Dashboard in your browser"]
        app -. "only when you start<br/>a report or Evolve" .-> cli["Your own CLI"]
    end
    cli -. "with your account" .-> ai["Your AI provider"]
```

### What happens when you do ask AI

| You start | What your CLI gets | Before it runs |
|---|---|---|
| **A report on a Claude session** | The conversation, resumed as a throwaway copy | You click the button |
| **A report on a Copilot session** | A digest: up to 60 of your prompts (first 1,000 characters each), the session's title, project folder name, recap and statistics, including the names of the skills and subagents it used | You click the button |
| **Evolve** | Up to 60 of your prompts (first 1,000 characters each) | You tick a consent box, and the server refuses to run without it |

Your CLI sends this to whichever AI provider it's set up to use, under that account's terms. Session Insights doesn't check which account that is, so **for work, use the one your employer approved**.

These runs are locked down. Claude gets no tools, no MCP servers and none of your own hooks, and is asked not to save a transcript of the run. Claude Code can still keep some files of its own. Copilot only keeps a tool to view files, and is denied reading, writing, shell and web access. Copilot does save each run, so Session Insights tries to delete that copy afterwards.

A Claude report runs in the session's own project folder, but it loads only your own Claude Code settings and `CLAUDE.md`, not the project's, so an API address or sign-in set only in the project is not used. Managed settings still apply. What the session already recorded, including instructions loaded then, is still part of the resumed conversation.

What isn't covered yet:

- Hooks and plugins from your own Copilot setup can still run and see the digest.
- Traces can stay behind in Copilot's own logs. The whole copy can stay behind when Session Insights is stopped during a run or can't delete it. Session Insights says so with the run where it can.
- Copies of earlier runs can still be there: of Copilot reports (since version 1.8.1) and of Evolve runs with Copilot CLI (since version 1.4.0) that were cancelled, timed out or interrupted, up to and including version 1.13.0. Session Insights does not delete those. To delete a copy, enter `/resume` in Copilot CLI, look for sessions in the folders `ai-session-stats-report` and `ai-session-stats-evolve`, and delete them there.
- Hooks that your organisation sets in Claude Code's managed settings can still run in a Claude run.

### Usage history, only if you say yes

Claude Code and Copilot CLI clean up old transcripts after a while. If you want your Trends to go back further than that, Session Insights can keep its own record of figures about your sessions. It asks first, and works fine if you say no.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/usage-history-question-dark.png">
  <img src="docs/images/usage-history-question-light.png" alt="The question about keeping a usage history, with the buttons Keep and Do not keep, and neither chosen in advance">
</picture>

- **Two separate questions.** One for the figures (counts, tokens, dates, model names, a session id, the project as a code and whether a harness plugin was in use) and one for the names of the subagents, skills and plugins you use. Neither answer is chosen for you.
- **Not your conversations.** No prompts, answers, file contents or paths. With the second permission, the names of subagents, skills and plugins are kept exactly as written, including names you made up.
- **Not sent by the app.** Session Insights itself never sends these files anywhere. A sync or backup program that copies the data folder copies them too.
- **Yours to manage.** In **Settings** you can see what's stored, **Export** it as a JSON file, **Clear** it, or switch it off, which also withdraws your permission.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/settings-usage-history-dark.png">
  <img src="docs/images/settings-usage-history-light.png" alt="The Usage history card in Settings with permission given: both switches on, what is stored, and Clear and Export">
</picture>

The [user guide](docs/user-guide.md#usage-history) explains the questions, the Settings card, and what happens when something goes wrong.

### What is stored, and for how long

Everything Session Insights keeps is in one folder: `%LOCALAPPDATA%\SessionInsights`. If you configured another data folder (the `SessionInsights__DataRoot` variable or the app's `DataRoot` setting), your data is kept there instead, apart from the files named in the next paragraph; the app itself, its tools, the update log and the earlier app versions stay in the default folder.

Set another data folder with the environment variable `SessionInsights__DataRoot`. When you set only `DataRoot` in `appsettings.json`, the status line script, the tray and the launcher still use the default folder, so the allowance file and the notification status file that they write stay there, and the tray does not see the notification switch that you set in **Settings**. The launcher then also looks in the default folder, so a click on a Windows notification may not work.

If you change the data folder, the old one stays as it was. Withdrawing, **Clear** and **Export** reach only the folder that is configured now. Uninstalling also deletes the default folder, but not another folder you used before. Move or delete that one yourself.

| Stored | Kept until |
|---|---|
| Reports you asked for (these can quote your session), one folder per session ID in `reports`. They stay when the session itself is gone from the list | You delete the files or uninstall |
| Application logs (built to leave prompts out, but they can include local paths and session IDs) | Replaced over time: at most 14 daily files |
| The update log (it holds local paths) | You uninstall |
| Copies of earlier app versions, one per update, and of a version that failed to install. A copy can hold a settings file of the app that you changed yourself | You uninstall |
| Settings, a local access token, IDs of hidden sessions and your latest Claude allowance | You uninstall |
| Your [Windows notifications](docs/user-guide.md#windows-notifications) switch, and a status file the tray writes with what Windows says about them (no session data) | You uninstall |
| [Usage history](#usage-history-only-if-you-say-yes), only if you give permission: figures about your own sessions (counts, tokens, dates, model names, a session id, the project as a code and whether a harness plugin was in use), never prompts, answers, file contents or paths | You **Clear** it, switch it off or uninstall. There is no time limit |
| The names of subagents, skills and plugins you use, only with a second, separate permission | You **Clear** the history, switch names or usage history off, or uninstall |
| With usage history: the key that turns a project into its code, and the time of your last **Clear** | You switch usage history off or uninstall. A **Clear** keeps them |
| A record of your answers to those two questions, including when you confirmed session folders | You uninstall |
| If you confirmed session folders: a code for each folder and the key that makes the codes | You switch usage history off or uninstall |

Your browser keeps a few things for the dashboard too: your theme, density, sidebar and shortcut choices, and the last version whose What's new note you saw, until you clear the browser's site data. The access token and the version you just updated to are kept for the open tab only. Your browser's history keeps the addresses you visited, including the ID of a session you opened and the code of a project you picked in Trends. The text you search for in Sessions stays in the open tab and is gone after a reload; the address holds only a random code for it. Session Insights 1.13.0 and older did put that text in the address, and opening an old link with a search can record it once more. Clear your browser history to remove those addresses. A browser that syncs its history can copy them.

Session Insights reads your prompts into memory and doesn't write them to disk itself, apart from what a report quotes. You may recognise one in a session title, because an unnamed session is titled after its first message. While it runs, it also holds the times that belong to each prompt in memory, for figures inside one session. It does not write those times to disk.

Outside that folder:

- The installer adds a Start Menu shortcut, an entry in Windows **Installed apps**, and two scheduled tasks that start the app at logon.
- For [Windows notifications](docs/user-guide.md#windows-notifications), Setup also writes two keys in the registry for your Windows account only, under `HKEY_CURRENT_USER\Software\Classes`: `session-insights` (the link a notification click uses, pointing at the launcher `SessionInsights.Open.exe` in the app folder, which sits inside the data folder) and `Applications\SessionInsights.Open.exe` (the name **Session Insights**, which browsers show when they ask whether to open the link). It also gives the Start Menu shortcut an application id, so Windows attributes the notifications to Session Insights. Once notifications have been shown, Windows keeps its own settings entry for that application id, under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings`.
- The tray keeps one Windows registry value, `LastNotifiedUpdateTag` (just a version tag such as `v1.2.4`), under `HKEY_CURRENT_USER\Software\SessionInsights\Tray`, so it tells you about a release only once.
- When you update from the dashboard, a temporary scheduled task named `SessionInsightsUpdate-…` starts the updater and removes itself.
- Evolve, and reports on Copilot sessions, use empty working folders in your temp folder. A report on a Claude session runs in that session's own project folder.
- If you use the MSDC harness, the update check refreshes Claude Code's plugin catalog.
- Three other changes happen only when you ask: a set of [deny rules](#keep-claude-code-away-from-the-app) in your Claude Code settings, **Update** on the Harness page, which updates the MSDC harness plugin of that CLI, and **Open in Desktop**, which has Claude Code import the session into the Claude desktop app. If you continue it there, Claude Code by default keeps that session without an end date, instead of removing it after some time. Uninstalling Session Insights does not change that.

Uninstalling:

- deletes the whole folder, the shortcut, the Installed apps entry, the tasks and that registry value (and its `SessionInsights` key, if nothing else is in it). The folder is deleted after Setup has closed and the result is not checked, so files can stay behind without a message;
- removes the two `Software\Classes` keys above and Windows' own notification settings entry for Session Insights (that one key only), and first tries to clear Session Insights' notifications from the Action Center (if that step fails, the uninstall goes on);
- removes those deny rules again, or tells you if it couldn't;
- in a data folder you configured, deletes Session Insights' own files and leaves the folder and other files alone. A message names what stayed (see [Uninstall with another data folder](docs/user-guide.md#uninstall-with-another-data-folder));
- leaves the `statusLine` entry in your Claude Code settings if you set up the allowance card; remove it yourself;
- leaves a copy that Copilot CLI saved of a report or Evolve run, if one is still there. Let a run finish before you uninstall. If Session Insights said that a copy may still be there, delete it before you uninstall, because the message goes away with the app: enter `/resume` in Copilot CLI, look for sessions in the folders `ai-session-stats-report` and `ai-session-stats-evolve`, and delete them there.

Your original sessions belong to Claude Code and Copilot, so those stay where they are.

### What goes over the network by itself

Only update checks:

- The Session Insights server asks GitHub whether there's a new release: at startup, every four hours, and when you choose **Check for updates** in the dashboard or the tray. It never asks more than once every 15 minutes. The request fetches public release information. GitHub sees your IP address, as with any request. There is no setting to switch the check off.
- The tray icon and the browser never ask GitHub themselves. They read the result from the local server. Two local endpoints that need no token (`/update-status` and `/update-status/check`) answer with version numbers only.
- If you use the MSDC harness, your CLI checks its plugin marketplace.

None of these sends your prompts or session data. The dashboard loads no outside fonts, scripts or trackers, and the browser is told to block them.

### GDPR (or AVG, if you're Dutch)

The GDPR is a [ground rule](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md) for how this project is built: a change that can't meet it doesn't ship. That describes the design, not a legal judgement of how you use the app. In practice:

- **Data minimisation:** it is made to read your sessions and nobody else's, and stores only what's listed above.
- **Purpose limitation:** your data is used to show you your own sessions and your own usage, and for nothing else.
- **Your permission:** usage history and names are off until you give permission, and you can take it back in **Settings** at any time.
- **Transparency:** this page says what goes where, and the source code is here to check it.
- **Access and portability:** reports are Markdown files, **Export** in **Settings** saves the stored usage history and your answers as a JSON file, and the rest is ordinary files in the data folder.
- **Deletion:** **Clear** deletes the stored usage history, and switching it off also withdraws your permission. You can also delete a file yourself, or uninstall (what that removes is listed above). None of these reaches copies you saved, backups, or copies that a sync or backup program made.

## Install it

You need Windows and some Claude Code or Copilot CLI sessions. You don't need admin rights or .NET.

1. Download `SessionInsights-Setup.exe` from the [latest release](https://github.com/qvotaxon/ai-session-stats/releases/latest) and run it.
2. Windows may warn you, also about a signed file: a signature does not guarantee that SmartScreen stays silent ([Microsoft on SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)). [Check the signature](#check-the-signature) first, and choose **More info** and then **Run anyway** only when that check passes. The installer of a version before 1.13.0 is not signed, so it cannot pass; use the [verified install](#verified-install) for it.
3. Open **Session Insights** from the Start Menu. A startup page shows while the server starts, and the dashboard opens in a new tab once the server answers. The first start can take up to three minutes, so there is no need to click again.

After that, **Settings** in the dashboard (Home links to it) and the tray icon's menu offer an update when there is one, and it is checked before it is installed. The dashboard asks you to confirm first, and refuses while a report or Evolve run is still going. Stuck? See the [user guide](docs/user-guide.md#troubleshooting). One exception: an install that was only updated to the version that adds [Windows notifications](docs/user-guide.md#windows-notifications) needs Setup run again to register them.

### Set up the Claude allowance

The allowance card reads your limits from Claude Code's status line. Add this to `%USERPROFILE%\.claude\settings.json`, merged with what's already there:

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"C:\\Users\\YOUR_NAME\\AppData\\Local\\SessionInsights\\app\\claude-statusline.ps1\""
  }
}
```

Replace `YOUR_NAME` with your Windows account folder name and restart Claude Code. If `CLAUDE_CONFIG_DIR` is set, use the `settings.json` in that folder instead. Your limits usually appear after Claude Code's next response.

The script saves only your limit percentages and reset times. It doesn't read your Claude credentials. If the command or the script changes later, Home warns you. Administrators can pin it for everyone, as the [user guide](docs/user-guide.md#for-administrators-pin-the-status-line-with-claude-code-managed-settings) explains.

## Check what you install

Every stable release since 1.5.0 is built by GitHub Actions on GitHub's own servers from this repository's code, and comes with a signed record of its files and the commit (a [build provenance attestation](https://docs.github.com/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds)). From version 1.13.0, one workflow on GitHub's hosted runners builds the app, signs its unsigned program files, and makes, checks and attests the update archive. We assess this process ourselves as SLSA Build Level 3 ([specification v1.2](https://slsa.dev/spec/v1.2/build-requirements)). No other party has assessed it, and it says nothing about how the dependencies were built.

From that version the same release run signs the installer, the uninstaller, the programs of Session Insights and the libraries that arrive without a signature. It signs them before it makes the archive, the checksums, the list of components (SBOM) and the attestations. The archive, the checksums and the attestations cover the signed files. Before publishing, a separate job checks the signatures, and builds Setup a second time to compare it with the signed one ([how signing works](docs/adr/0031-sign-the-app-and-its-installer-in-the-release-workflow-with-a-one-time-code-for-each-release.md)). The maintainer approves each stable release.

Files that their makers already signed, such as Microsoft's and the GitHub CLI, keep that signature. Our signature on a library from someone else shows who packaged it, not who wrote it ([third-party notices](THIRD-PARTY-NOTICES.md)). Session Insights does not code-sign the PowerShell scripts, including `install.ps1`, or preview builds.

An update from the tray or the dashboard does not replace the uninstaller, so after an update from a version before 1.13.0 the uninstaller is still the unsigned one.

For a signed file, Windows shows the name on the certificate as the publisher: the maintainer's name, as in the [Licence](#licence) section, not the account name `qvotaxon`. The list of installed apps in Windows still shows `qvotaxon`.

A signature shows who published a file and that it has not changed since. It does not guarantee that SmartScreen stays silent ([Microsoft on SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)): a new certificate or a new file can still be warned about.

You can check a release in four ways.

### The tray does it for you

From version 1.8.2 on, every update is checked before it's installed: it must come from this repository's release workflow, from the commit of the release it claims to be, and be newer than what you have. If any check fails, nothing is replaced and the tray tells you why. A checksum alone is never enough.

### Verified install

For the first install, this script checks that the release workflow attested the installer for the commit of the release, and only then runs it. It doesn't check the installer's signature. It doesn't need a GitHub account or anything installed:

```powershell
Invoke-WebRequest -Uri https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 -OutFile install.ps1
# read install.ps1 first, then:
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

Add `-Version` and a version number, such as `-Version 1.13.0`, for a specific release. <!-- x-release-please-version -->
If any check fails, Setup doesn't start. More about what it checks, and what it needs, is in the [user guide](docs/user-guide.md#verified-install).

### By hand

With the [GitHub CLI](https://cli.github.com/), download an asset and its `.sigstore.json` bundle from the release page and run:

```sh
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-Setup.exe.sigstore.json
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-win-x64.zip.sigstore.json
```

This works without logging in. The archive also comes with a signed list of its components (an SPDX SBOM). To tie an asset to one specific release, and for older releases, see [verify a release](docs/user-guide.md#verify-a-release).

What this proves: the update archive and the installer were built from this repository's code by its release workflow, and the record names the commit. From version 1.13.0 the installer and the programs also hold code signatures. What it doesn't prove: that the code is free of bugs.

### Check the signature

For version 1.13.0 or later, run in PowerShell, in the folder with the download:

```powershell
Get-AuthenticodeSignature .\SessionInsights-Setup.exe | Format-List Status, @{ n = 'Publisher'; e = { $_.SignerCertificate.GetNameInfo('SimpleName', $false) } }, @{ n = 'Thumbprint'; e = { $_.SignerCertificate.Thumbprint } }
```

It only reads the file. Run the installer only when `Status` is `Valid` and `Thumbprint` is the one in `tools/signing/certificate-thumbprint.txt` [at that release's tag](docs/user-guide.md#check-the-signature). Anything else, also `NotSigned`: do not run it, and download it again from the release page. The installer of a version before 1.13.0 or of a preview build is not signed and shows `NotSigned`. `Publisher` is the maintainer's name, as in the [Licence](#licence) section, not the account name `qvotaxon`; the certificate can add a few words to it. Both must be right: a changed file can still show the right thumbprint.

## Security

A dashboard that reads your AI sessions should be hard to fool. This is what it does to make sure of that.

### The right server, and only yours

- **Only your computer can reach it.** The server listens on `127.0.0.1` only, rejects requests from other websites, and requires a secret token for all session data.
- **The dashboard opens only against the real server.** Before the tray, the Start Menu or a notification opens the dashboard, it checks that the program answering is the Session Insights server you installed. If another program is using its address, nothing opens, and notifications and update notices pause until it's gone. The tray tells you when you open the dashboard from its icon; the Start Menu and a notification may show no message.
- **The token goes to that server only.** It's handed over only after that check, never inside a page the server sends, and the dashboard removes it from the address bar as soon as it has read it.
- **No links from the web.** Session Insights never asks your browser to open the app, and no page it serves links to a `session-insights:` address. If a web page asks your browser to open Session Insights, cancel it, and never tick **Always allow**.

### Updates that prove where they came from

- **From version 1.8.2 on, every update is checked before it's installed**: it must have a signed build record from this repository's release workflow, from the commit of the release it claims to be, and be newer than what you have. A checksum alone is never enough, and the checker comes with Session Insights, not whatever happens to be on your computer.
- **Nothing half-done.** If a check fails, nothing is replaced. If the update itself fails, the updater puts back the version you had, and tells you if that fails too.
- **Your first install can be checked the same way.** See [Check what you install](#check-what-you-install).

### Your data on disk

- **Files restricted to your account.** The access token, your consent record and the usage history are created with Windows permissions for your account only, with no inherited permissions from the folder above. Administrators and backup tools can usually still read them. If Windows won't accept those permissions, the usage history isn't switched on. Reports, logs and the other files have the permissions of the folder they are in.
- **The project as a code.** The usage history stores each project as a code made with a random key, not as a name or a path. The key is kept in the same folder, so whoever can read the files, or a copy of them, can check whether a code belongs to a folder they know.
- **Folders are checked.** A session folder you set yourself that isn't your own stops the app from starting (one set in a Session Insights option must also be inside your Windows user folder), and links inside a session folder that lead to a network location or to someone else's folder aren't followed (see [Your prompts are your business](#your-prompts-are-your-business)).

### Keep Claude Code away from the app

- **Deny rules, if you want them.** In **Settings** you can add deny rules that stop Claude Code's file tools from editing the app, its tools folder and your Claude Code settings file. You see the exact rules first, you can remove them again, and nothing else in the file is touched. Two things to know: they don't stop shell commands, and the rule on your settings file also blocks Claude Code's own edits to it, such as `/statusline`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/settings-deny-rules-dark.png">
  <img src="docs/images/settings-deny-rules-light.png" alt="Settings with the Claude Code deny rules turned on">
</picture>

### What it can't do

A program already running under your Windows account can read the same files you can, including the access token.

Found a security issue? Please [report it privately](SECURITY.md), not in a public issue.

## Windows notifications

Session Insights can show a Windows notification (a toast) from the tray. They are off until you turn them on in **Settings**, and a notification shows only the project label, Claude or Copilot, and a fixed line of text: never a title, prompt, path or token. Today nothing in a stable release raises one yet; the notifications that matter are planned (see [What's next](#whats-next)). How they work, what Windows keeps, and what to do when they don't appear: see [Windows notifications](docs/user-guide.md#windows-notifications) in the user guide.

## What's next

From *what happened* towards *what could go better*, without ever grading you:

- **Notifications that matter:** a Windows notification when a session is waiting for you, or when your disk is filling up
- **This machine:** find out what your agents left on your disk (worktrees, task output, build folders) before it's full, and clean it up safely
- **Working style:** patterns in how your sessions run, described, never scored
- **Repositories:** which of your projects trip up your agent, and why
- **Recommendations:** what to change, with the evidence next to it
- **Periodic reviews:** your week, month or year in the app

These are plans, so they may change. See what already shipped in the [changelog](CHANGELOG.md).

## Read more

| I want to... | Go to |
|---|---|
| Use it, or fix something that's stuck | [User guide](docs/user-guide.md) |
| Know what a figure means | [Metric definitions](docs/metrics.md) |
| Report a vulnerability | [Security policy](SECURITY.md) |
| Contribute, as a person or an AI agent | [CONTRIBUTING.md](CONTRIBUTING.md) |
| Know why it's built this way | [Decision records](docs/adr/) |
| Build on the API | [API contract](docs/api-contract.md) |

## Licence

Copyright 2026 Jordy Vervloed ([qvotaxon](https://github.com/qvotaxon)). Licensed under the [Apache License, Version 2.0](LICENSE). See [NOTICE](NOTICE) for the attribution to keep when you redistribute this work. Third-party components keep their own licences, listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
