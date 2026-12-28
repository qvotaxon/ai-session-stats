# Can the app tell a business licence from a personal one, per CLI? (issue #250)

## Result

| CLI | Source | #244 |
| --- | --- | --- |
| Claude Code | `claude auth status --json`, field `subscriptionType`, accepted only together with `authMethod` `claude.ai` and `apiProvider` `firstParty`. Only `team` counts as business today. | Could be unblocked, only if the owner accepts the exception and settles the detection gap below. |
| Copilot CLI | No usable source. Always **unknown**. | Stays blocked for Copilot. |

**Proposal: treat unknown as personal**: it gets the warning and, while the setting of #244 is on, it is refused.

**Blocker for Claude Code:** with only `ANTHROPIC_BASE_URL` set, a saved claude.ai login stays the active credential while requests go through the gateway [documented: [gateways][cc-gateways]]. No documented way was found for the app to detect this reliably, so the check can answer "business" while the prompt goes somewhere else.

Four points wait for the owner's decision; the first three are proposals:

1. Accepting `subscriptionType`, an exception to the "documented mechanism only" criterion of #244.
2. Counting sign-ins with an API key, Bedrock, Vertex or Foundry as unknown.
3. Refusing every Copilot user while the setting is on.
4. The detection gap: a custom endpoint, and keys or credentials set in a settings file (an `env` block or `apiKeyHelper`), cannot be seen reliably. Keep #244 blocked for Claude Code too, or accept that the check can be wrong for such a user and say so in the app.

Two limits of this investigation are large. The Copilot CLI is not installed on the machine used, so everything about it comes from vendor pages and vendor source code. For Claude Code, one signed-in run was made; signed-out, key, token, cloud-provider and offline behaviour were not tested (see [Not verified](#not-verified)).

"Business" here means a plan under commercial terms: Claude Team or Enterprise, Copilot Business or Enterprise. It says nothing about what is stored; for Claude commercial users the standard retention period is 30 days [documented: [data usage][cc-data]].

## How to read this document

- **[documented]**: a first-party vendor documentation page says it. All pages were read on 2026-12-28.
- **[vendor source]**: first-party source code that the vendor publishes, read on 2026-12-28. It is not the same as documentation.
- **[observed]**: seen in a run for this investigation, on Claude Code 2.1.358.
- **[unknown]**: neither settles it.

"Not found" means not found in the pages and files listed under [Sources](#sources). It does not prove that something does not exist.

## Claude Code

Version installed: 2.1.358.

### What was run

`claude auth status --help`, `claude auth --help`, `claude auth status --json` and `claude auth status --text`, on an account that was already signed in. Nothing was signed in or out and no setting was changed. The output was filtered before it was shown: key names, the values of a few enumeration fields, and for `--text` only the line labels.

- [observed] The JSON has the keys `loggedIn`, `authMethod`, `apiProvider`, `analyticsDisabled`, `projectsDirectory`, `configDirectory`, `loginExpiresAt`, `consoleProfileSignInOffered`, `consoleProfileSignInFirst`, `email`, `orgId`, `orgName`, `subscriptionType`, `storedClaudeAiLogin`, `planTier` and `storedLoginOrganizationUuid`. The exit code was 0.
- [observed] `authMethod` was `claude.ai`, `apiProvider` was `firstParty`, and `subscriptionType` was not a business value.
- [observed] The `--text` output has lines labelled `Login method`, `Organization`, `Email` and `Sign-in ends`.

So the output holds account data (email address, organisation name and ids, local folders). The app may keep only the three values it decides on, and must not log, store or show the rest.

### Sources and whether #244 may use them

| Source | First-party documented? | Usable |
| --- | --- | --- |
| `claude auth status`: command, JSON output, exit code 0 signed in and 1 not | Yes [documented: [CLI reference][cc-cli]] | Yes |
| Field `authMethod`: `none`, `claude.ai`, `oauth_token`, `api_key`, `api_key_helper`, `third_party` | Yes [documented: [CLI reference][cc-cli]] | Yes, as a guard |
| Field `subscriptionType` | Partly. It is a field of `AccountInfo` in the Agent SDK reference, with no list of values [documented: [TypeScript SDK][cc-sdk]]. The CLI reference and the authentication page do not name it as a field of `auth status` | Proposed: only with the owner's exception (awaiting decision) |
| Field `apiProvider` | Partly, the same way: `AccountInfo` gives "such as `firstParty` or `bedrock`" [documented: [TypeScript SDK][cc-sdk]] | As a guard, under the same exception |

Not usable:

| Source | Why |
| --- | --- |
| Field `planTier` | Not found in any vendor page. #244 reports that it does not identify a Team plan |
| `claude auth status --text`, line `Login method` | The command is documented, the content of this line is not. It is text for people |
| `/status` | Shows the login method, but only in an interactive session [documented: [authentication][cc-auth]] |
| `.credentials.json` | Its location is documented [documented: [authentication][cc-auth]], its fields are not, and it holds tokens. Not read; the app never reads it |
| Other files in the Claude Code folders, session transcripts | The directory page says `~/.claude.json` holds account details and describes the transcripts; it lists no plan field [documented: [.claude directory][cc-dir]]. Not inspected here. #244 reports that transcripts hold no plan type |
| Agent SDK `accountInfo()` | Documented, but it is a method of a running SDK session and the reference read is for TypeScript; the app is .NET and would need a new dependency |

**Awaiting the owner's decision.** The body of #244 still asks for a documented mechanism only. A comment on #244 records an exception for `subscriptionType`, but comments are context. The proposal is that the owner puts the exception in the body, or rejects it, before anyone builds on it.

### Sign-ins with a key, a token or a cloud provider

Claude Code picks one credential in this order: cloud provider variables, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_API_KEY`, `apiKeyHelper`, `CLAUDE_CODE_OAUTH_TOKEN`, Anthropic profile and federation credentials, and the `/login` subscription. A gateway sign-in replaces several of these, and a profile can rank above or below the login [documented: [authentication][cc-auth]]. So a stored Team login does not show that a call uses it. That is why the rule below also checks `authMethod` and `apiProvider`, and looks for a key or token.

**An API key and the app's calls.** The app calls Claude Code with `-p` ([effective provider investigation](cli-effective-provider.md)). In non-interactive mode (`-p`) a present `ANTHROPIC_API_KEY` is always used, while interactive mode asks for approval first [documented: [authentication][cc-auth]]. What `auth status` reports for a key that is present but not approved is not documented and was not tested. It could report `claude.ai` while the app's own call uses the key. So a present key must count as unknown, whatever `authMethod` says.

| Sign-in | What the documentation says | Licence result |
| --- | --- | --- |
| claude.ai login | `authMethod` `claude.ai` | By `subscriptionType` |
| `CLAUDE_CODE_OAUTH_TOKEN` (`claude setup-token`) | Needs a Pro, Max, Ultra, Team or Enterprise plan [documented: [authentication][cc-auth]]; `authMethod` `oauth_token` is the likely value | Unknown: the plan behind the token is not shown by any documented field |
| API key, auth token, `apiKeyHelper` | `api_key`, `api_key_helper` are documented values | Unknown: see the note below |
| Bedrock, Google Cloud, Foundry | `third_party` is a documented value | Unknown: not a Claude plan |

**Awaiting the owner's decision.** The data usage page counts API use and third-party platforms as commercial [documented: [data usage][cc-data]]. They are still not Team or Enterprise plans, and the status does not say whose account a key belongs to. A personal developer account also has API keys. The proposal is to count these sign-ins as unknown; the owner may decide to count them as business.

Which JSON values each of these sign-ins really gives, and whether `subscriptionType` stays in the output while a key or token overrides the login, was not tested.

### Custom endpoint

`ANTHROPIC_BASE_URL` points Claude Code at a gateway. Setting only that variable does not replace the subscription: requests route through the gateway, but the saved claude.ai login remains the active credential [documented: [gateways][cc-gateways], "Subscriptions and gateways"]. `authMethod`, `apiProvider` and `subscriptionType` can then all look like a Team login. A custom endpoint must therefore count as unknown.

The difficulty is seeing it:

- The variable can come from the shell or from the `env` block of a settings file, and the settings value wins over the shell [documented: [connect to a gateway][cc-connect]; see also [#124](cli-effective-provider.md)]. So looking at the app's own environment is not enough.
- No documented `auth status` field was found that reports the endpoint, and what the command shows with a custom one was not tested. `/status` shows it, but only interactively [documented: [connect to a gateway][cc-connect]].
- Reading settings files was out of scope in #124; their `env` blocks can hold keys and tokens, and managed settings can come from other places than a file.
- The managed setting `allowedProviders` can block gateways [documented: [gateways][cc-gateways]], but an organisation must set it and the app has no documented way to check it.

### Stability, signed out, unknown plan

- `configDirectory` and `loginExpiresAt` have documented version notes [documented: [CLI reference][cc-cli]]. `subscriptionType` has no documented value list and no stability promise.
- The command has changed and had faults: it once reported a stored Console key as `claude.ai`, and the stored `subscriptionType` could get lost when a profile request failed during a token refresh [documented: [changelog][cc-changelog]]. A missing value must therefore count as unknown, also for a user who has a Team plan.
- Signed out: exit code 1 [documented: [CLI reference][cc-cli]] and, as the enumeration suggests, `authMethod` `none`. Not tested.
- Values seen so far: `team` on a Team account and a personal value on a personal account, both reported on #244. The Enterprise value is not known. No documented value means "unknown plan".

## Copilot CLI

Version installed: **none**. No `copilot` command was found, neither on the path nor in the usual install folders, so no command was run. The Copilot home folder exists; its `config.json` was opened for its key names only, and none is about a plan.

### Sources and whether #244 may use them

| Source | First-party documented? | Tells the plan? | Usable |
| --- | --- | --- | --- |
| `/user [show\|list\|switch]` | Yes [documented: [command reference][cp-ref]] | Manages signed-in accounts; no plan is documented. Interactive | No |
| `/usage`, `/session info` | Yes [documented: [command reference][cp-ref]] | Session metrics and details; no plan is documented. Interactive | No |
| `copilot config` | Yes [documented: [command reference][cp-ref]] | Settings; no plan | No |
| `COPILOT_GITHUB_TOKEN`, `GH_TOKEN`, `GITHUB_TOKEN`, `gh` sign-in, own provider | Yes [documented: [authentication][cp-auth]] | These are ways to sign in. With your own provider or offline mode no GitHub sign-in is needed at all | No |
| Microsoft Entra sign-in (public preview, Windows and macOS) | Yes [documented: [authentication][cp-auth]] | No plan is documented. Model requests can go to Microsoft 365 Copilot when the user has that licence. Result: unknown | No |
| Plan shown in the GitHub settings pages | Yes [documented: [view your plan][cp-plan]] | Yes, for a person in a browser | No |
| REST `GET /orgs/{org}/members/{username}/copilot` | Yes [documented: [REST][cp-rest]] | `plan_type` is `business`, `enterprise`, `unknown` or `access` | No, see below |
| REST `GET /orgs/{org}/copilot/billing` | Yes [documented: [REST][cp-rest]] | `plan_type` is `business`, `enterprise` or `access` | No, see below |

The two REST endpoints are only for organisation owners, need a token with `manage_billing:copilot` or `read:org`, and need the organisation's name [documented: [REST][cp-rest]]. They answer a question about an organisation and its members, not which plan the CLI is using on this machine. A normal developer cannot use them, and the app must not ask for owner rights.

Not usable, because not documented as a supported interface:

| Source | What was found |
| --- | --- |
| Copilot SDK, session `gitHubAuth.getStatus`, field `copilotPlan` (for example `individual_pro`, `business`) | [vendor source] The .NET SDK has it, and marks the type and the method `[Experimental]` [SDK source][cp-sdk]. The same data has `copilot_plan` (`individual`, `business`, `enterprise`). The simpler `getAuthStatus` of the SDK has no plan field. Not found in the documentation pages read |
| `copilot_internal` endpoints of GitHub | [vendor source] The SDK describes part of the user data as a passthrough from such an endpoint. Internal; not called |
| Files in the Copilot home | The configuration directory page describes `config.json` as automatically managed state, including authentication, and lists no plan field [documented: [configuration directory][cp-dir]] |
| A `ghe.com` sign-in host | It suggests an enterprise, but no page says that it shows the plan |

The SDK field is the only route found that could answer the question for the account the CLI uses. It is worth watching. Using it now would need an experimental interface, a new NuGet package (owner approval), a CLI session, and tests with real accounts. Whether it needs the network, writes files or works with the installed CLI is [unknown].

### Stability, signed out, unknown plan

There is no usable source, so there is nothing stable to read. The documented REST field has `unknown` as a value; the SDK field is optional and may be absent. Both must count as unknown.

## The rule for "unknown"

This rule is the proposal of this investigation. It depends on the four points that await the owner's decision (see [Result](#result)).

The licence is **business** only when all of these hold; everything else is **unknown or personal**:

1. The CLI is Claude Code.
2. The status command ran with the same executable, environment, home folder and working folder as the AI call, finished in time, exited with 0 and gave readable JSON.
3. `authMethod` is `claude.ai`.
4. `apiProvider` is `firstParty`.
5. `subscriptionType` is on a fixed list of confirmed business values. Today the list holds `team` only. `enterprise` is added when the value is confirmed on an Enterprise account, not guessed.
6. No `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `apiKeyHelper`, Anthropic profile or federation credential is present.
7. No custom endpoint (`ANTHROPIC_BASE_URL` or a provider's base URL variable) is configured.

**Conditions 6 and 7 cannot be checked completely.** The app can see whether a variable exists in the environment it gives the CLI (the name only, never the value). It cannot see reliably what a settings file adds, including keys, tokens and `apiKeyHelper`, nor which profile or federation credential Claude Code would pick. So even with all the checks it can make, the rule can return a wrong "business". This is open point 4 for #244.

A missing field, a new value, an error, a timeout or a signed-out CLI is unknown. Unknown is treated as personal for refusing, because the point of the check is that data only leaves under a business plan, and a wrong "business" cannot be undone. The message should still differ: say "could not be determined" for unknown, and do not call it personal. A personal account's data *may* be used for training: that depends on a privacy setting that the status does not show [documented: [data usage][cc-data]].

This has a cost: an Enterprise user, and every Copilot user, including those on Business or Enterprise, would be refused while the setting is on. They could turn the setting off; the text should say why the result is unknown. **Whether refusing all Copilot users is acceptable awaits the owner's decision.**

The app reads only the running user's own account status, keeps only the three values needed for the decision, and does not need to store them. That keeps it within data minimisation (GDPR) and ADR-0017.

## Network and how often

**Network.** Whether `claude auth status` works without a network was not tested. No page says it needs one. It can refresh a login token: the changelog describes fixes for a refresh that the command did not finish saving [documented: [changelog][cc-changelog]]. So it can contact the network and write files. It makes no documented model call. The app should allow for both outcomes: a failed or slow check is unknown. The REST endpoints for Copilot need the network; for the SDK route this is [unknown].

**How often.** The account and the credential can change at any time (`/login`, a new variable), so:

- check right before every AI call of the app, inside the single gate of #258, and do not reuse an earlier result for that decision;
- check once when the app shows the warning (at startup or when the page opens), and it may keep that result in memory for display only;
- no timer.

How long the command takes was not measured. If it is too slow to run before every call, that is a follow-up decision; a cached "business" result could let a call through after a switch to a personal account. Even a check just before the call leaves a small gap in which the user can switch.

## Recommendation

These are proposals; the four points under [Result](#result) await the owner's decision.

- **Claude Code**: use `claude auth status --json` with the rule above. Test business, personal, unknown and signed-out with made-up output. Before release, confirm on real sign-ins what was not tested here.
- **Copilot CLI**: report unknown. Do not call the SDK, internal endpoints or the REST endpoints. Look again when GitHub documents a CLI command or a supported SDK field for the plan.
- **#244**: for Claude Code it could be unblocked only if the owner puts the exception in its body **and** accepts the detection gap (custom endpoint, and keys or credentials set in a settings file); otherwise it stays blocked until Claude Code reports the endpoint and the active credential in a documented way that covers these. It stays blocked for Copilot.

## Not verified

- Claude Code output when signed out; with an API key, auth token, OAuth token, `apiKeyHelper`, profile or cloud provider; with a custom base URL; and without a network. A probe that would have run the status command in separate empty configuration folders with made-up credentials was not permitted, and was not done in another way.
- The `subscriptionType` value for Enterprise, and for Pro, Ultra and Free accounts. No Team or Enterprise account was used here; the `team` value comes from #244.
- How long `claude auth status` takes, and which files and network calls it causes.
- Everything about a running Copilot CLI: no version, no help output, no status.
- Whether the Copilot SDK's plan field is filled, and with which values, for any real account.
- Other Claude Code versions than 2.1.358. #244 reports `subscriptionType` on 2.1.355.

## Sources

All read on 2026-12-28.

- [Claude Code CLI reference][cc-cli]
- [Claude Code authentication][cc-auth]
- [Claude Code data usage][cc-data]
- [Claude Code and LLM gateways][cc-gateways]
- [Connect Claude Code to a gateway][cc-connect]
- [Claude Agent SDK, TypeScript reference][cc-sdk]
- [Claude Code changelog][cc-changelog]
- [The .claude directory][cc-dir]
- [Copilot CLI configuration directory][cp-dir]
- [Copilot CLI command reference][cp-ref]
- [Authenticating Copilot CLI][cp-auth]
- [Viewing and changing your Copilot plan][cp-plan]
- [REST API for Copilot user management][cp-rest]
- [Copilot SDK source code][cp-sdk] (files `dotnet/src/Generated/Rpc.cs`, `dotnet/src/Types.cs` and `nodejs/src/generated/rpc.ts` on `main`)

[cc-cli]: https://code.claude.com/docs/en/cli-reference
[cc-auth]: https://code.claude.com/docs/en/authentication
[cc-gateways]: https://code.claude.com/docs/en/llm-gateway
[cc-connect]: https://code.claude.com/docs/en/llm-gateway-connect
[cc-data]: https://code.claude.com/docs/en/data-usage
[cc-sdk]: https://code.claude.com/docs/en/agent-sdk/typescript
[cc-changelog]: https://code.claude.com/docs/en/changelog
[cc-dir]: https://code.claude.com/docs/en/claude-directory
[cp-dir]: https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-config-dir-reference
[cp-ref]: https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-command-reference
[cp-auth]: https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/authenticate-copilot-cli
[cp-plan]: https://docs.github.com/en/copilot/how-tos/manage-your-account/view-and-change-your-copilot-plan
[cp-rest]: https://docs.github.com/en/rest/copilot/copilot-user-management
[cp-sdk]: https://github.com/github/copilot-sdk
