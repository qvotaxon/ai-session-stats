# ADR-0030 – Open a Claude session in the desktop app through the Claude CLI

## Status

Proposed (2026-12-24). Becomes Accepted when the #745 pull request merges.

## Prologue (Summary)

In the context of continuing a Claude Code session in the Claude desktop app from the session detail page, facing the rule of ADR-0003 that a web request never becomes a way to run arbitrary commands and a desktop app without a documented link to an existing session, we decided for running the fixed command `claude --desktop --resume <id>` in a hidden console and judging it by its exit code, to achieve that the same session opens in the app with no client input other than a GUID and a `force` flag, accepting that the reason of a refusal is mostly unknown because the CLI does not run this command with redirected output.

## Discussion (Context)

- ADR-0003 covers terminals only: the server builds the command, and the terminal comes from a fixed list. The desktop app is not a terminal, and the terminal choice also applies to Copilot sessions. ADR-0003 stays as it is; this record adds a second launch next to it.
- Checked by hand on Windows x64 with Claude Code 2.1.358 and a Claude subscription, on throwaway sessions:
  - With redirected output the command exits with code 1 and says that `--desktop` cannot run non-interactively.
  - In a hidden console without redirection it exits with code 0 in about 1.6 seconds, and the app's own log shows that it imported and focused the session.
  - An unknown session id, and a session running in the background, both exit with code 1.
- Not checked: a missing desktop app, a sign-in without a subscription, ARM64 Windows, and a session open in an interactive terminal. Claude Code's documentation says that a session open in another terminal is not moved, that with a Console account or API key sign-in the user gets a choice instead, and that on a third-party provider or a Claude apps gateway the command is not available.
- Non-goals: opening Copilot sessions in another app, and VS Code.

Options considered:

- **A `claude://` link.** Rejected: the documented links only start a new session.
- **The command in a visible terminal.** Rejected: it would show the reason of a refusal, but opens a window the user did not ask for on every use.
- **The desktop app as an entry in the terminal list.** Rejected: that list chooses a terminal type, and the saved choice also applies to Copilot sessions.

## Solution (Decision)

- The client sends a session id, which must be a GUID, and `force`. The CLI path comes from the configuration, the folder from the session index, and the arguments are fixed and passed as a list.
- The checks of ADR-0003 apply unchanged: a running report blocks, activity within 5 minutes needs `force`, and the working folder must exist. A Copilot session is refused.
- The command runs in a hidden console, with no redirection and a limit of 20 seconds, after which its process tree is stopped. It is not tied to the request, so leaving the page does not stop it halfway.
- Exit code 0 is success. After any other code the server asks `claude --version`, and names the version when it is older than the documented minimum (2.1.285, or 2.1.334 on ARM64 Windows). Otherwise one message lists the likely causes.
- Logs hold the exit code or the error type, never a path, a session id or CLI output.
- We will not parse the CLI's text, read the desktop app's files or logs, or write to them.

## Consequences (Results)

- Positive: no client input reaches the command other than the GUID, and no shell string is composed.
- Positive: unlike the terminal launch, a failure is seen and reported.
- Negative: most refusals share one message with several possible causes.
- Negative: the feature depends on the CLI keeping this flag and its exit codes. Trigger to revisit: a Claude Code release that documents a link to an existing session, or that allows redirected output for `--desktop`.
- Negative: if the command does not finish within 20 seconds, stopping its process tree can also close a desktop app that this command has just started. An app that was already running is not affected.
- Negative: a desktop app started by this command can inherit `NoDefaultCurrentDirectoryInExePath=1` (ADR-0003, amendment of 2026-12-26) until it is restarted.
