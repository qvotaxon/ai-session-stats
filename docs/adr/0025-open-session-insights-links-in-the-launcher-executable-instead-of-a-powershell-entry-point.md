# ADR-0025 – Open session-insights links in the launcher executable instead of a PowerShell entry point

## Status

Accepted (2026-12-18). Supersedes the click path and the launcher rules of [ADR-0022](0022-show-toasts-from-the-tray-and-open-them-through-a-per-user-protocol-handler.md), as listed in its Solution, and this ADR's listener scope (Solution 1.3) is superseded by [ADR-0027](0027-open-the-dashboard-only-from-a-launcher-that-checks-every-listener-on-its-port-at-the-moment-of-opening.md); the rest of ADR-0022 and of this ADR stands.

## Prologue (Summary)

In the context of opening the dashboard from a Session Insights toast, a `session-insights:` link, the tray or the Start Menu, facing a toast click that took 3 to 4 seconds because a cold Windows PowerShell entry point spent most of that time looking up the port's listener, against the owner's target of under one second, we decided for moving the whole click path (argument checks, single-instance lock, listener and executable-path check, health probe, token read and browser start) into the launcher executable `SessionInsights.Open.exe`, with a native read of the TCP listener table and no PowerShell, and for one rule in all three launchers that none of them opens a page while a process other than the installed server listens on the port, to achieve a click that opens the page in a fraction of a second with fail-closed checks, accepting a second implementation of the launcher logic in C# that the PowerShell identical-code test cannot cover until the other launchers move to .NET, a link that is now validated once instead of twice, a token read inside a compiled executable, and a click that opens nothing while another program holds the port.

## Discussion (Context)

What ADR-0022 decided and what changes:

- ADR-0022 (Accepted 2026-12-12) decided the toast channel (the tray polls an authenticated loopback endpoint and shows the toast), the click (a per-user protocol handler registered by Setup) and the launcher rules (three entry points that share five identical PowerShell functions, the protocol entry point being a separate script that never starts tasks or waits).
- The #427 pull request first built that click path as two hops. Setup registers `"<app folder>\SessionInsights.Open.exe" "%1"`, and the executable checked the link and started the system Windows PowerShell with `-NoProfile -NonInteractive -ExecutionPolicy Bypass -File` and an entry point script, which checked it again. That build was installed and measured, and it was rejected for its speed (below). This ADR replaces it before it merged; ADR-0022's amendment in the #427 pull request was trimmed to match.
- Moving the click path into the executable contradicts ADR-0022 in two places: the protocol entry point is no longer a script, and the launchers no longer share one identical set of functions. The first build's executable also documented itself as reading no token and making no request (a code comment and the unmerged amendment, not ADR-0022's accepted text); the executable now does both.
- No launcher opens a page while a process other than the installed server listens on the port. This extends ADR-0022's browser rule to the tray and the Start Menu launcher.
- A changed decision needs a new ADR (`.github/instructions/adr.instructions.md`). The rest of ADR-0022 is not changed, so this ADR supersedes only the parts listed in its Solution.

Forces and evidence:

- **The first build, as the owner saw it** on the installed test build of the #427 pull request (2026-12-17):
  - about 3 seconds from click to page;
  - with the tray quit, a click opened the token-free startup page;
  - the test toast showed with the notifications switch off;
  - Edge, Chrome and Firefox each named "Session Insights" in their prompt, through the registered `FriendlyAppName`, with "Always allow" unticked;
  - rejected inputs opened nothing and no console window flashed;
  - five rapid invocations through a link, `window.open` and an iframe opened one tab, and two quick clicks on different links opened one tab, by design of the lock.
- **A timing probe on the same build** (7 runs, a fresh process each, medians of stages each timed on its own):
  - a hidden Windows PowerShell start: 194 ms;
  - the entry point with a rejected argument: 270 ms;
  - the first listener-state lookup (loading the NetTCPIP module, whose `Get-NetTCPConnection` reads the TCP table through CIM): 1921 ms;
  - the re-check before the token read: 368 ms;
  - the NetTCPIP import alone: 1002 ms;
  - a CIM query without that module: 688 ms cold and 458 ms warm;
  - the launcher executable's own start, with a refused argument: 160 ms.
  
  The two listener lookups add up to about 2.3 seconds. The native read that this ADR uses, with process ids, was not measured: the probe measured only a .NET listener list without process ids, at 2.8 ms in a process that was already running.
- **The owner's stopwatch:** the tray's "Open dashboard", which runs the same PowerShell functions in a process that has already loaded them, opens the page almost instantly; a toast click and the Start Menu entry took 3 to 4 seconds. The time was in the cold PowerShell path, not in the browser.
- **The owner's target:** a toast click opens the page in under one second, as fast as "Open dashboard".
- **The security properties of ADR-0016 and ADR-0022 must survive:**
  - one raw argument checked against a closed grammar, with nothing decoded and no shell;
  - a session-local single-instance lock;
  - the listener's executable path checked against the installed server's, fail-closed, immediately before the token is read;
  - the token read at click time and put only into the fragment of the address opened through the process API;
  - never starting a task and never waiting for the server.
- **The updater moves the app folder during an update** (ADR-0024), so no process the launchers start may keep its working directory there.
- **The release publishes the executable** for `win-x64`, self-contained, single file and trimmed, on `ubuntu-24.04`. The .NET tests run on Windows in CI. The release workflow runs only for a release or the release pull request.
- **The owner plans to move the tray, the Start Menu launcher and the updater from PowerShell to .NET** (#499). This ADR does not wait for that.

Non-goals:
- changing the page grammar, the registered command or the browser prompt name;
- changing the tray poll, the endpoint, the status file, the toasts or the AUMID;
- the Start Menu launcher's speed: it keeps starting the tasks and waiting, and the owner expects it to be used at most for the first start;
- widening the listener check beyond today's IPv4 `127.0.0.1` scope;
- signing the executable;
- the move of the other launchers to .NET (#499).

Options considered:

- **Keep the click path as first built.** It lost: 3 to 4 seconds per click, against a target of under one second.
- **Faster lookups inside PowerShell: one CIM query without the NetTCPIP module, and one lookup fewer.** It lost. Estimated from the stage medians at about 1.9 s from click to browser, which misses the target.
- **A native lookup inside PowerShell, compiled at run time with `Add-Type`.** It lost.
  - Estimated at about 1.0 s from click to browser. The compile alone measured 231 ms; the lookup after it was not measured.
  - Every click would start the C# compiler from a hidden PowerShell, a pattern that endpoint security products watch for, with a risk of alerts or blocks on centrally managed machines.
  - The owner rejected it.
- **The launcher hands the click to the running tray.** It lost:
  - it needs a new inter-process channel with its own caller check;
  - the tray may not be running, so the PowerShell path would still be needed;
  - it changes ADR-0022 as much as this option does.
- **The executable does only the lookup and passes the result to PowerShell.** It lost: the entry point would have to trust its caller's input, and the PowerShell start remains.
- **The Start Menu entry through the executable too**, either fully (starting the tasks and waiting) or as a fast path that falls back to the script. It lost:
  - the first puts task starts and waiting into the click binary, which ADR-0022 forbids for the click path, and the operating system's task interface needs COM support that trimming turns off;
  - the second adds a second mode to the executable for an entry point the owner does not use after the first start.
- **Wait for the move of all launchers to .NET (#499).** It lost: the owner did not want #427 to wait for it.
- **Amend ADR-0022 instead.** It lost: the change replaces a decision rather than clarifying it, and the owner decided for a new ADR.

## Solution (Decision)

What we will do:

1. **The click path is the executable.** Setup keeps registering `"<app folder>\SessionInsights.Open.exe" "%1"` per user, with `FriendlyAppName` `Session Insights` (unchanged). The executable starts no PowerShell. In order, it:
   1. **Checks the argument and the link.**
      - It accepts exactly one argument and checks the raw command line in the exact form `"<own path>" "<link>"`.
      - The raw link: at most 100 characters; no `%`, `"`, `\`, whitespace or control character; the exact prefix `session-insights:open?page=`; and a page that matches the grammar of ADR-0022 (`sessions`, `settings`, `changelog`, or `session/<id>` with `<id>` a GUID in canonical `D` form).
      - Nothing is decoded. The route comes from fixed text, never from the argument.
   2. **Takes the session-local lock** `Local\SessionInsights.ProtocolOpen` without waiting. When another invocation holds it, or the previous holder ended without releasing it, it does nothing.
   3. **Reads the listener.**
      - It reads the IPv4 TCP listener table (`GetExtendedTcpTable` with `TCP_TABLE_OWNER_PID_LISTENER`) and keeps the listeners on `127.0.0.1:5180`. None: *nothing listens*.
      - Otherwise it reads each owning process's executable path (`QueryFullProcessImageName` with limited query rights) and compares it, ignoring case, with `SessionInsights.Web.exe` in the folder of its own executable path, which it reads through the same call.
      - All match: *the installed server*. Anything else, including a path it cannot read, a table that changed size between calls, or any failed call: *another process*.
   4. With another process listening, **opens nothing**.
   5. With the installed server listening, **probes `/health` once** (no proxy, no redirect, 2 s timeout); only a 200 counts. If the probe fails, it opens the token-free startup page from its own folder, once.
   6. **Re-checks immediately before reading the token**, repeating the listener check of step 3:
      - another process now: it opens nothing;
      - nothing listens: the token-free startup page.
   7. **Opens the page.** With the installed server still listening, it reads the token from the user's token file, in the data folder that the `SessionInsights__DataRoot` environment variable names or else the default one (as the PowerShell launchers do). It then opens `http://127.0.0.1:5180/<route>#token=<token>` through the process API. When the token is missing or invalid, it opens the page without a fragment. It starts the browser with a working directory outside the app folder.
   8. **Holds the lock** for about 3 seconds after the browser start, so a burst of links opens one tab, then exits.
2. **No launcher opens a page while another process holds the port.**
   - This holds for the executable, the tray and the Start Menu launcher, at the check made immediately before the token would be read, whatever an earlier health check said.
   - Only *nothing listens*, and the installed server that did not answer, give the token-free startup page.
   - The tray says so in its notification area message. The executable and the Start Menu launcher open nothing.
3. **Fail-closed.** Every failed call, exception or unexpected value means no token read and either nothing or, in the two cases of point 2, the token-free startup page. No failure reads as the installed server. No managed exception leaves the executable or reaches a log.
4. **Two PowerShell launchers.**
   - `start-session-insights.ps1` and the tray keep the five shared functions of ADR-0022 (`Read-ApiToken`, `Test-InstalledServerListening`, `Get-LaunchUrl`, the page-grammar function and the three-way listener result), identical in both. The identical-code test covers those two files.
   - `Get-LaunchUrl` uses the three-way listener result for point 2.
   - The entry point script is removed.
   - The Start Menu launcher keeps starting the tasks and waiting up to 180 s.
5. **The C# copy is tested on its own.**
   - The executable's tests cover every rule above, including:
     - the argument tests ADR-0022 requires (an embedded quote, a space, a `%`-encoded character, a backslash, a second argument and an overlong string each open nothing and start nothing);
     - the order of the checks (argument, lock, listener, probe, re-check, token);
     - the three listener results and point 2;
     - N concurrent invocations giving one tab.
   - Until #499 moves the other launchers to .NET, parity with the PowerShell copy is checked by:
     - a test that compares the page-grammar text and the link prefix in both languages;
     - one shared file of links, routes and launch outcomes, with their expected results, that both test suites read.

What we will not do:

- Start PowerShell, a shell or any process other than the browser from the click path; start or stop a task; wait for the server beyond the one probe; decode the argument; write the token anywhere, log it or put it in an exit code.
- Compile code at run time, or add a package (the executable uses the .NET base library only; the build-time trimming package approved for ADR-0022's amendment stays).
- Widen or narrow the listener check beyond today's IPv4 `127.0.0.1` scope.

What this replaces in ADR-0022, and nothing else:

- Solution 2 and 3 as they describe the protocol entry point as a script;
- the entry-point rules in "What we will not do";
- the entry-point sentence of "Token handling";
- "Launcher rules", replaced by points 1, 2 and 4 above;
- the threat-model items "Argument splitting and decoding", "How the token is read at click time" and "When the server is not running", where they name the entry point script;
- the required tests "the registered command line (`-File`, ...)", "the entry point has no `CmdletBinding`" and "a listener other than the installed server makes the entry point open nothing", replaced by point 5 and, for the last one, extended to all three launchers.

What stands unchanged from ADR-0022 and its amendment (restated by reference, so this ADR stands alone with it):

- the channel (Solution 1), the per-incident Tag and Group (Solution 5), off and blocked (Solution 6), source installs (Solution 7), the identity and the AUMID `SessionInsights.Desktop` (Solution 4);
- the scheme `session-insights`, the per-user registration with `Root: HKA` and `uninsdeletekey`, the foreign-key warning, and the launcher build route (`.NET 10` `WinExe`, single file, self-contained, trimmed, published on `ubuntu-24.04`);
- the polled endpoint `GET /api/v1/notifications/pending`, the tray poll and its runspace, the status file, the wire values, the stale-file rule, the settings write, the test notification, the toast content and the uninstall clearing;
- token handling, the privacy limit, the rest of the threat model, the accepted residual risks and the other required tests.

Changes to ADR-0022's threat model:

- **The argument reaches compiled code without passing through a second command line**, and no shell or script host sees it. The link is now checked once, by the executable. The first build checked it twice, once in each hop. Defence in depth is therefore reduced. It is accepted because the second check guarded a hand-off between two processes that no longer exists.
- **The executable reads the token.** It sits in the user's own app folder, which only that user can write (ADR-0016), so it adds no new party that can reach the token.
- **The executable-path check reads both paths through the same call**, with limited query rights. Where Windows refuses that for a process of another security context, the check fails closed, as `Get-Process` did.
- **The executable makes one loopback request (`/health`) without a proxy**, so the required test that a system proxy and a PAC file give no proxied request now covers the executable as well as the tray poll.

## Consequences (Results)

Positive:

- The click path loses the PowerShell start and the module and CIM lookups. Estimated from the stage medians: about 0.2 to 0.4 s from click to browser start. The baseline of about 2.7 s is derived (the sum of the stage medians of the executable start, the entry point start and the two listener lookups). The probe also timed the entry point in its natural mode, which took 3.5 s (median 3514 ms), in line with the owner's 3 to 4 s; that run did extra lookups (a warm listener lookup, a second health call and a read of the TCP table), so it is not the baseline.
- No `-ExecutionPolicy Bypass`, no script file and no second command line on the click path.
- All three launchers apply the same rule when another process holds the port.
- The executable is the first step of the move to .NET (#499).

Negative:

- **The rules exist twice.** The listener check, the grammar and the address builder are in PowerShell and in C#, and no identical-text test can compare them. A shared file of expected results and a grammar and prefix comparison bound the drift until #499.
- **The link is validated once instead of twice** (see the threat model).
- **The executable reads the token and makes a loopback request**, so a reviewer of token handling must read C# as well as PowerShell.
- **The executable grows** by the HTTP client the probe needs.
- **A slow start.** One of seven measured starts of the executable took 933 ms, against a median of 160 ms; the cause was not measured. Accepted; an issue is opened only if it recurs in the acceptance check A1.
- **The first click after an update may miss the target.** Every release has a new executable, and the updater's own comment notes that Defender's cloud check can hold a never-seen executable for a minute or more on its first run.
- **A click opens nothing while another program holds the port.** In the Start Menu launcher that can come only after its 180-second wait.
- **More listener lookups when the dashboard does not open.** A click on the installed, running server keeps its one lookup. A tray click after the tray last saw the server down, and every click that finds no installed server, adds one three-way lookup; the first such click in the tray process also loads the NetTCPIP module.
- **The Start Menu entry keeps taking several seconds**, because it keeps the PowerShell launcher that starts the tasks and waits; the owner accepts that.

Results on the build of this decision (recorded by the #427 pull request):

- A1, click to page with the executable: real toast clicks were practically instant, too fast to time by hand (owner, 2026-12-18). The protocol link through the shell to the start of the browser process took 472, 474 and 491 ms, median 474 ms, page load excluded (measured during the work). One cold run with a stand-in server, the first start of a freshly copied executable, took about 1.38 s from start to the page request (measured during the work).
- E1, compared with the tray's "Open dashboard": the tray item and the toast click were both very fast. With the server stopped, the tray opens the startup page, which shows "Still waiting for the server..." after 30 s, and no balloon appears (owner, 2026-12-18).
- A4, Edge, Chrome and Firefox: the prompt name, "Always allow", and whether a raw `"`, space or `%` reaches the handler: in all three browsers the prompt name is unchanged from the earlier check ("Session Insights"), "Always allow" is off, and `window.opener` is null. Every refused or malformed link opens nothing and starts nothing, 13 cases among them quotes, a space, `%22`, `../x`, a backslash, an absolute URL, a nested link, a duplicate page, an invalid GUID, the wrong case, a fragment and a 300-character link (owner, 2026-12-18).
- Five rapid invocations give one tab: five calls through an anchor click, `window.open` and iframes each opened one page (owner, 2026-12-18).
- With another program listening on the port and the server stopped, the toast link, the tray and the Start Menu open nothing, and the tray shows its message: protocol links (the refused ones included), the Start Menu launcher and the tray's "Open dashboard", "Open changelog" and icon click opened nothing; the tray showed the balloon text; no launcher sent the token; after the port was freed every launcher worked again (owner and measured during the work, 2026-12-18).
- No proxied request from the executable's `/health` probe with a system proxy and with a PAC file: not testable on this machine. With a PAC file that proxies everything, Windows and .NET still sent 127.0.0.1 directly, while other traffic was proxied and the positive controls never were (measured during the work; owner agreed, 2026-12-18). The executable also disables the proxy in its HTTP client (code, reviewed).
- The real self-update from the released 1.10.0 to the first release that contains this change (acceptance check 12) is not yet done. Owner: the repository owner. Trigger: that release is published.

Follow-ups, each with an owner or a trigger:

- ADR-0022's status line becomes `Superseded by ADR-0025 (<date>)`, limited to the parts listed in this ADR's Solution, keeping its link to ADR-0016, in the same commit that sets this ADR to Accepted. Owner: the owner. Trigger: the owner approves this text in the #427 pull request.
- The C# and PowerShell parity tests are interim and go when the tray and the Start Menu launcher move to .NET. Owner: #499. Trigger: those launchers moved.
- The executable's size and start time with the HTTP client, measured on the release build. Owner: #413. Trigger: the first build of this change.
