# Writing

The interface is in English. It reads like a precise colleague: plain, short, specific, and never cheerful about a problem.

## Voice

- Say what is true and what to do next. "Copilot CLI is signed in with a personal plan. AI features through Copilot are blocked." Not "Oops, something's not right!"
- Name the cause. "In this session the agent waited 9 min at 4 permission prompts."
- No exclamation marks, no jokes in states, no blame ("you forgot").
- Use the user's own words for their own things: their findings, their ratings ("Smooth", "Some friction", "Hard going").
- Describe the session, the repository, the setup or the harness, never the user (ADR-0029). The subject of a problem is not "you", and no value word ("slow", "poor", "productive", "better at") describes the person. "You" is fine for the user's own actions and choices ("You applied this on 3 Dec").

### Describe the work, not the person

The rule is ADR-0029. These examples show the wording it asks for.

| Do not write | Write |
|---|---|
| "You needed 2.3 corrections per 10 prompts, worse than usual." | "2.3 corrections / 10 prompts, ↑ 0.4 vs your median (12 sessions)." |
| "Your productivity dropped this week." | No such figure exists. |
| "checkout-service: clearly worse" | "checkout-service: Much more friction vs your median repository. Main cause: builds and tests fail more often." |
| "You were slow to reply." | Inside one session only: "Your turn: 4 min." |
| "5 smooth sessions in a row!" | No streaks. |
| "Rate more sessions to unlock insights." | "Too little data: 4 of 10 sessions in this repository needed." |
| "You should write better prompts." | "Option: add a project instructions file. In this repository the agent searches 3 times longer before its first edit than your median (8 sessions)." |
| "Agents waited on you for 53 minutes today." | "In this session the agent waited 9 min at 4 permission prompts." |

## Labels

- **Sentence case** everywhere: page titles, buttons, column headers, menu items. Product names keep their own case (Claude Code, Copilot CLI).
- **Buttons start with a verb** and say what happens: "Remove worktree", "Scan again", "Write report". Avoid "OK", "Submit" and "Yes" outside an inline confirmation.
- **Confirmations repeat the consequence:** "Delete permanently? 184 GB, too large for the Recycle Bin."
- **Settings** have a title that names the thing and a description that says what is read, sent or changed, and what is not.
- **Empty and blocked states** say what is missing and how to get it: "Too little data: 4 of 10 sessions needed."

## Numbers and units

| What | Format | Example |
|---|---|---|
| Large counts | Compact with one decimal above 1,000 | 1.2M tokens, 637K, 20.0K |
| Sizes | One decimal below 100, whole numbers above; MB below 1 GB | 42.7 GB, 184 GB, 922 MB |
| Durations | Largest two units | 3h 10m, 41 min, 1m |
| Percentages | Whole numbers; one decimal only where it matters | 82%, 6.4% |
| Rates | Value, unit, per what | 1.2 corrections / 10 prompts, 1.4 GB/min |
| Comparisons | Signed, with the basis | ↓ 12% vs your median |
| Missing values | "not available" for data the source lacks, "too little data" for a sample below the minimum, "—" only in tables where the column does not apply | |

Never show zero for a value that is not available. Thousands separators as the user's locale formats them.

## Dates and times

- Relative for recent activity: "4 min ago", "2 hours ago", "41 days ago"; the exact date and time in a tooltip.
- Absolute for reports and periods: "30 Nov to 6 Dec", "Week 49".
- 24-hour clock. Show the time zone only when it differs from the user's.

## Errors

State what failed, why if known, and what the user can do, in that order: "Folder not deleted. esbuild.exe in node_modules is in use by node.exe. Close the dev server and try again." Keep technical detail (an exception message) in the application log, one click away, not in the main message.

## Examples and fixtures

Examples in docs, tests, fixtures and screenshots use made-up names ("checkout-service", "Fix rounding in basket totals"). Never a real repository, client, employer or person, and never a local path.
