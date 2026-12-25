# Session Insights

**Your AI agent says it's done. Session Insights shows you the receipts.**

[![Latest release](https://img.shields.io/github/v/release/qvotaxon/ai-session-stats)](https://github.com/qvotaxon/ai-session-stats/releases/latest)
[![SLSA Build Level 3](https://slsa.dev/images/gh-badge-level3.svg)](#check-what-you-install)
[![Licence: Apache-2.0](https://img.shields.io/github/license/qvotaxon/ai-session-stats)](LICENSE)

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
| **Reports** | Have your own CLI write up a session in Markdown, ready to download. |
| **Evolve** | Typed the same request for the fifth time this week? Evolve spots the pattern and drafts a reusable skill. It never installs one for you. |
| **Claude allowance** | How much of your 5-hour and 7-day limits is left, before you find out the hard way. Needs a [one-time setup](#set-up-the-claude-allowance). |
| **Harness health** | For MSDC harness users: which version you run, how it behaves, and whether there's an update. |

Press <kbd>Ctrl</kbd>+<kbd>K</kbd> for the command palette: pages, sessions and actions in one search box.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/sessions-dark.png">
  <img src="docs/images/sessions-light.png" alt="The Sessions list with the detail panel of one session open">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/session-usage-dark.png">
  <img src="docs/images/session-usage-light.png" alt="The Usage tab of a session: tokens by model, and the turns of the main agent next to those of its subagents">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/evolve-dark.png">
  <img src="docs/images/evolve-light.png" alt="Evolve after an analysis, with suggested skills and the sessions they came from">
</picture>

The numbers try to be honest. Each figure on Home and Harness is [defined](docs/metrics.md), you're only compared with yourself, and if something can't be known, it says so instead of guessing.

## Your prompts are your business

A tool that reads your AI sessions deserves some suspicion. Here is the short version:

- **Browsing your sessions makes no AI calls.** The dashboard runs on your computer.
- **Your prompts go to AI only when you ask.** Reports and Evolve do that, through the CLI you already use. There is no Session Insights server for them to pass through.
- **Nobody else is in it.** Session Insights reads your own sessions, never those of colleagues. There is no manager view, and [no setting to create one](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md).
- **It helps you and never judges you.** Session Insights describes your sessions, your repositories and your setup. It gives no score, rank or target for you, and has no report to print or share ([ADR-0029](docs/adr/0029-session-insights-helps-the-developer-and-never-evaluates-them.md)).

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

These runs are locked down. Claude gets no tools, no MCP servers and no hooks, and doesn't save the run. Copilot only keeps a tool to view files, and is denied reading, writing, shell and web access. Copilot does save each run, so Session Insights deletes that copy afterwards.

A Claude report runs in the session's own project folder, but it loads only your own Claude Code settings, not that project's settings or `CLAUDE.md`, so an API address or sign-in set only in the project is not used. Managed settings still apply. What the session already recorded, including instructions loaded then, is still part of the resumed conversation.

What isn't covered yet:

- Hooks and plugins from your own Copilot setup can still run and see the digest.
- Traces can stay behind in Copilot's own logs, and the whole copy if a run is cancelled or times out.

### What is stored, and for how long

Everything Session Insights keeps is in one folder: `%LOCALAPPDATA%\SessionInsights`. If you configured another data folder (the `SessionInsights__DataRoot` variable or the app's `DataRoot` setting), your data is kept there instead; the app itself, its tools, the update log and the earlier app versions stay in the default folder.

| Stored | Kept until |
|---|---|
| Reports you asked for (these can quote your session) | You delete the files or uninstall |
| Application logs (built to leave prompts out, but they can include local paths and session IDs) | Replaced over time: at most 14 daily files |
| The update log | You uninstall |
| Copies of earlier app versions, one per update (no personal data) | You uninstall |
| Settings, a local access token, IDs of hidden sessions and your latest Claude allowance | You uninstall |
| Your [Windows notifications](#windows-notifications) switch, and a status file the tray writes with what Windows says about them (no session data) | You uninstall |
| [Usage history](docs/user-guide.md#usage-history), only if you give permission: figures about your own sessions (counts, tokens, dates, model names, a session id and the project as a code), never prompts, answers, file contents or paths | You **Clear** it, switch it off or uninstall. There is no time limit |
| The names of subagents, skills and plugins you use, only with a second, separate permission | You **Clear** the history, switch names or usage history off, or uninstall |
| With usage history: the key that turns a project into its code, and the time of your last **Clear** | You switch usage history off or uninstall. A **Clear** keeps them |
| A record of your answers to those two questions, including when you confirmed session folders | You uninstall |
| If you confirmed session folders: a code for each folder and the key that makes the codes | You switch usage history off or uninstall |

Session Insights reads your prompts into memory and doesn't write them to disk itself, apart from what a report quotes. You may recognise one in a session title, because an unnamed session is titled after its first message.

Outside that folder, the installer adds a Start Menu shortcut, an entry in Windows **Installed apps**, and two scheduled tasks that start the app at logon. For [Windows notifications](#windows-notifications), Setup also writes two keys in the registry for your Windows account only, under `HKEY_CURRENT_USER\Software\Classes`: `session-insights` (the link a notification click uses, pointing at the launcher `SessionInsights.Open.exe` in the app folder, which sits inside the data folder) and `Applications\SessionInsights.Open.exe` (the name **Session Insights**, which browsers show when they ask whether to open the link). It also gives the Start Menu shortcut an application id, so Windows attributes the notifications to Session Insights. Once notifications have been shown, Windows keeps its own settings entry for that application id, under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings`. The tray keeps one Windows registry value, `LastNotifiedUpdateTag` (just a version tag such as `v1.2.4`), under `HKEY_CURRENT_USER\Software\SessionInsights\Tray`, so it tells you about a release only once. When you update from the dashboard, a temporary scheduled task named `SessionInsightsUpdate-…` starts the updater and removes itself. Reports and Evolve use empty working folders in your temp folder. If you use the MSDC harness, the update check refreshes Claude Code's plugin catalog. The only other change is one you have to ask for: a set of [deny rules](#security) in your Claude Code settings.

Uninstalling deletes the whole folder, the shortcut, the Installed apps entry, the tasks and that registry value (and its `SessionInsights` key, if nothing else is in it); the folder is deleted after Setup has closed and the result is not checked, so files can stay behind without a message. It also removes the two `Software\Classes` keys above and Windows' own notification settings entry for Session Insights (that one key only), and it tries to clear Session Insights' notifications from the Action Center first (if that step fails, the uninstall goes on). It removes those deny rules again (or tells you if it couldn't). In a data folder you configured, it deletes Session Insights' own files and leaves the folder and other files alone; a message names what stayed (see [Uninstall with another data folder](docs/user-guide.md#uninstall-with-another-data-folder)). Your original sessions belong to Claude Code and Copilot, so those stay where they are.

### What goes over the network by itself

Only update checks:

- The Session Insights server asks GitHub whether there's a new release: at startup, every four hours, and when you choose **Check for updates** in the dashboard or the tray. It never asks more than once every 15 minutes. The request fetches public release information.
- The tray icon and the browser never ask GitHub themselves. They read the result from the local server. Two local endpoints that need no token (`/update-status` and `/update-status/check`) answer with version numbers only.
- If you use the MSDC harness, your CLI checks its plugin marketplace.

None of these sends your prompts or session data. The dashboard loads no outside fonts, scripts or trackers, and the browser is told to block them.

### GDPR (or AVG, if you're Dutch)

Full GDPR compliance is a [ground rule](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md) of this project: a change that can't meet it doesn't ship. In practice:

- **Data minimisation:** it reads your sessions and nobody else's, and stores only what's listed above.
- **Purpose limitation:** your data is used to show you your own sessions and your own usage, and for nothing else.
- **Your permission:** usage history and names are off until you give permission, and you can take it back in **Settings** at any time.
- **Transparency:** this page says what goes where, and the source code is here to check it.
- **Access and portability:** reports are Markdown files, **Export** in **Settings** saves the stored usage history and your answers as a JSON file, and the rest is ordinary files in the data folder.
- **Deletion:** **Clear** deletes the stored usage history, and switching it off also withdraws your permission. You can also delete a file yourself, or uninstall. Uninstalling removes the default folder after Setup has closed, without checking the result, so files can stay behind without a message; in a data folder you configured it removes Session Insights' own files, and a message names what stays or says that files can still be there ([details](docs/user-guide.md#uninstall-with-another-data-folder)). None of these reaches copies you saved, backups, or copies that a sync or backup program made.

## Install it

You need Windows and some Claude Code or Copilot CLI sessions. You don't need admin rights or .NET.

1. Download `SessionInsights-Setup.exe` from the [latest release](https://github.com/qvotaxon/ai-session-stats/releases/latest) and run it.
2. Windows may warn you, because the installer isn't code-signed yet. Choose **More info**, then **Run anyway**. Rather not? Use the [verified install](#verified-install) instead.
3. Open **Session Insights** from the Start Menu. A startup page shows while the server starts, and the dashboard opens in a new tab once the server answers. The first start can take up to three minutes, so there is no need to click again.

After that, the dashboard (Home and **Settings**) and the tray icon's menu offer an update when there is one, and check it before installing. The dashboard asks you to confirm first, and refuses while a report or Evolve run is still going. Stuck? See the [user guide](docs/user-guide.md#troubleshooting). One exception: an install that was only updated to the version that adds [Windows notifications](#windows-notifications) needs Setup run again to register them.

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

Every stable release since 1.5.0 is built by GitHub Actions on GitHub's own servers, and comes with a signed record of exactly what was built, from which commit (a [build provenance attestation](https://docs.github.com/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds)). The current release process meets SLSA Build Level 3. You can check a release in three ways.

### The tray does it for you

From version 1.8.2 on, every update is checked before it's installed: it must come from this repository's release workflow, from the commit of the release it claims to be, and be newer than what you have. If any check fails, nothing is replaced and the tray tells you why. A checksum alone is never enough.

### Verified install

For the first install, this script checks where the installer came from and which commit it was built from, and only then runs it. It doesn't need a GitHub account or anything installed:

```powershell
Invoke-WebRequest -Uri https://raw.githubusercontent.com/qvotaxon/ai-session-stats/main/scripts/install.ps1 -OutFile install.ps1
# read install.ps1 first, then:
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

Add `-Version` and a version number, such as `-Version 1.11.1`, for a specific release. <!-- x-release-please-version -->
If any check fails, Setup doesn't start. More about what it checks, and what it needs, is in the [user guide](docs/user-guide.md#verified-install).

### By hand

With the [GitHub CLI](https://cli.github.com/), download an asset and its `.sigstore.json` bundle from the release page and run:

```sh
gh attestation verify SessionInsights-Setup.exe --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-Setup.exe.sigstore.json
gh attestation verify SessionInsights-win-x64.zip --repo qvotaxon/ai-session-stats --signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml --deny-self-hosted-runners --bundle SessionInsights-win-x64.zip.sigstore.json
```

This works without logging in. The archive also comes with a signed list of its components (an SPDX SBOM). To tie an asset to one specific release, and for older releases, see [verify a release](docs/user-guide.md#verify-a-release).

What this proves: the file was built from this repository's code by its release workflow, and the record names the commit. What it doesn't prove: that the code is free of bugs.

## Security

- **Only your computer can reach it.** The server listens on `127.0.0.1` only, rejects requests from other websites, and requires a secret token for all session data.
- **Updates have to prove where they came from**, as described [above](#check-what-you-install). A failed update rolls back to the version you had.
- **Your Claude Code setup can protect the app.** In **Settings** you can add deny rules that stop Claude Code's file tools from editing the app, its tools folder and your Claude Code settings file. You see the exact rules first, you can remove them again, and nothing else in the file is touched. Two things to know: they don't stop shell commands, and the rule on your settings file also blocks Claude Code's own edits to it, such as `/statusline`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/settings-deny-rules-dark.png">
  <img src="docs/images/settings-deny-rules-light.png" alt="Settings with the Claude Code deny rules turned on">
</picture>

And what it can't do: a program already running under your Windows account can read the same files you can, including the access token.

Found a security issue? Please [report it privately](SECURITY.md), not in a public issue.

## What's next

The new design has shipped. Next, the plan is to go from *what happened* to *what could go better*:

- **Notifications:** a Windows notification when something needs you
- **Working style:** how you work with agents, and what that does to the result
- **Repositories:** which of your projects trip up your agent, and why
- **Recommendations:** what to change, with the evidence next to it
- **Periodic reports:** your week, month or year in review
- **This machine:** find out what your agents left on your disk before it's full

These are plans, so they may change. Follow along in [the epic](https://github.com/qvotaxon/ai-session-stats/issues/247), or see what already shipped in the [changelog](CHANGELOG.md).

## Windows notifications

Session Insights can show a Windows notification (a toast) when a session needs you. The notifications are off until you turn them on. The tray icon shows them, so they need the installed app with its tray icon running. Today the only notification you can raise yourself is the test notification below: the features that raise real ones, the disk watcher (#349) and the waiting-session alert (#408), are separate work.

### What a notification shows

A notification shows exactly three things: the project label, the session source (Claude or Copilot) and a fixed line of text. It never shows a session title, a prompt, a transcript, a file path or a token. A session title can come from the first prompt of a session, which is why it is left out. Nothing leaves your machine for this: the tray asks your own local server, and no push service or other host is involved. Like the rest of the app, it reads only your own sessions (see [Your prompts are your business](#your-prompts-are-your-business) and [ADR-0017](docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md); the design is in [ADR-0022](docs/adr/0022-show-toasts-from-the-tray-and-open-them-through-a-per-user-protocol-handler.md)).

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
- Deletion: uninstalling removes both files, also from a data folder you configured (see [What is stored, and for how long](#what-is-stored-and-for-how-long)). Uninstall also clears the notifications from the Action Center, removes the link type, the launcher's name and Windows' own per-app notification entry for Session Insights.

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
