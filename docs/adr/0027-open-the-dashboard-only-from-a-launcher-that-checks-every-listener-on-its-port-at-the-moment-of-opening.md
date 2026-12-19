# ADR-0027 – Open the dashboard only from a launcher that checks every listener on its port at the moment of opening

## Status

Accepted (2026-12-19)

## Prologue (Summary)

In the context of opening the dashboard from the tray, the Start Menu and notifications while the server may still be starting, facing the need for a listener rule that holds for every way a program can listen on that port and for one place that decides when the dashboard opens, we decided for counting every listener on the port in both address families, letting only a launcher that re-checks the listener at the moment of opening open the dashboard, and letting the startup page show progress only, to achieve that the dashboard and its token open only against the installed server, accepting that any other program on the port pauses the launchers, notifications and update notices, and that a notification clicked during startup needs one more click.

## Discussion (Context)

Forces:

- The server binds only `127.0.0.1`, so the installed server is the only program that is expected on the port.
- Only a launcher that checks the listener may open the dashboard; the startup page is token-free and shows progress only.
- The owner wants no extra click on the tray and Start Menu paths, and accepts one in the click executable's rare startup case.
- The click executable never waits and never starts a task (ADR-0025 l.47, l.122), so it cannot open the dashboard for a page that outlives it.

Non-goals: a client of our own built on WebView2, and the move of the launchers to .NET (#499).

Options considered:

- The startup page opening the dashboard itself. Rejected: opening stays with the launchers, which check the listener.
- A signed per-install challenge. Rejected: it adds an anonymous endpoint and a key to protect.
- The page asking the user to click again on every path. Rejected: an extra click everywhere. It is kept only for the click executable's rare startup case.
- A scheme link on the page. Rejected: ADR-0022 tells users that Session Insights never asks through the browser.
- A hand-off from the click executable to the tray, through a file or named events. Rejected: a new channel for a rare case, and named events cannot carry a session id.
- The click executable waiting. Rejected: ADR-0025 forbids it.
- A list of addresses to refuse. Rejected: two lists that can drift apart.

## Solution (Decision)

1. Every listening row on the port counts, in both IPv4 and IPv6. Only the installed server on `127.0.0.1` reads as the installed server. Any failed read of either table reads as another program.
2. The startup page shows progress and never navigates. It stops probing when the server answers or after 200 seconds, and its texts promise no automatic open.
3. A launcher that may wait, and that showed the startup page, waits and opens the dashboard as soon as `/health` answers and the re-check passes:
   - the tray waits for its own clicks;
   - the Start Menu launcher waits in its detached copy;
   - the click executable does not wait and hands nothing on (ADR-0025). When it shows the startup page, the page ends on a text that points to the tray icon or the Start Menu.
4. A wait ends with nothing opened when another program holds the port, or after 180 seconds.
5. Every automatic open goes through the existing re-check of the listener, right before the token is read.

What we will not do: add an endpoint or a key to the server, put the token in the startup page, or let the click executable wait or write anything.

This ADR supersedes [ADR-0025](0025-open-session-insights-links-in-the-launcher-executable-instead-of-a-powershell-entry-point.md) on one point only, the listener scope (Solution 1.3). The click path rules of ADR-0025 stand. It restates the startup-page behaviour of ADR-0016 and ADR-0022.

## Consequences (Results)

- A program on any address of the port blocks the launchers (owner: the maintainers; trigger: a user report of a blocked launcher).
- While such a program listens next to the running server, the tray's notifications and update notices pause. The tray says so once per appearance, and the dashboard keeps showing update availability in a tab that is already open (trigger: a user report of missed notices; owner: the maintainers).
- The Start Menu entry now shows the startup page at once (owner: the maintainers; trigger: a user report that the extra page is confusing).
- A notification clicked while the server is down or not yet healthy needs one more click, on the tray icon or the Start Menu (owner: the maintainers; trigger: the #499 move to .NET, or a later client of our own, which may remove the click).
- Two dashboard tabs can open when a Start Menu wait and a tray pending open overlap. This is accepted (owner: the maintainers; trigger: a user report of duplicate tabs).
- The #499 move to .NET takes over both the rule and the pending-open logic (trigger: its launcher slice starts). A later client of our own may revisit the click path.
- The real-socket tests that bind the any address run only where `CI=true`, because they raise a firewall prompt on a developer machine (owner: the maintainers; trigger: a CI runner that cannot bind the any address).
