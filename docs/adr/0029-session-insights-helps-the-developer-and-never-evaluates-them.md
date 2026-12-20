# ADR-0029 – Session Insights helps the developer and never evaluates them

## Status

Accepted (2026-12-20)

## Prologue (Summary)

In the context of Session Insights, which shows a developer how they work with AI agents per prompt, per session, per repository and over time, facing the risk that figures about the developer's own sessions are read, framed or reused as an evaluation of that developer (a score, a ranking, a target or a performance report), we decided for a ground rule next to ADR-0017 that the app helps the developer and never evaluates them, to achieve that every figure, label, recommendation and report describes a session, a repository, the setup or the harness against the developer's own history, and that a developer can look at their own data without pressure, accepting that some views are ruled out (a cross-session history of the developer's own pace, streaks and targets, printable or shareable reports) and that the rule is enforced by text and review, which can miss a framing.

## Discussion (Context)

On 2026-12-18 the owner decided that Session Insights is there to help a developer work better with AI. It must never put a developer under pressure, act as an employer, or map a developer's performance; the owner considers that not only out of scope but harmful. The app focuses on three things: the developer, the repository and the harness. Team data, Azure DevOps delivery data and delivered-work measures were dropped for this reason (#75 and #81 closed as not planned; #68, #69, #70 and #76 updated). Until now the principle was spread over a few issue texts and was not a rule that anyone could cite (#503). #503 asks for one rule and for its consequences: what counts as evaluating, what stays allowed, wording, reports, self-rated data, later measures and enforcement. This ADR holds that one decision. The items of the Solution say what it means in each of those places.

Text that already points this way: ADR-0017 (own sessions only, no comparison with other people), "Honest metrics" in `docs/design-system/patterns.md` (own baseline; unrated sessions are never counted as good), the README ("There is no manager view"), and the anti-gaming line of each developer-insights metric in `docs/metrics.md` (as pull request #559 proposes it; that text is not on main yet). Text that points the other way: "Honest metrics" opens with "Numbers in this app judge the user's own work".

Forces:

- The developer-insights epic (#247) and the usage epic (#41) add figures about the developer's own work: per prompt, per session, per repository and over weeks and months. Each of them can be read as a figure about the person rather than about the session.
- Some figures are built from the developer's own input (effort ratings, findings, corrections) or from the developer's own time (the time between turns, and the time a permission prompt waits for the developer's decision). They are the closest to a judgement of the person.
- The app is built and changed with AI agents, which follow written instructions and otherwise do not know the line (the same force as in ADR-0017).
- Several planned features touch the line: #373, #251, #256, #262, #263, #260 and #257.
- Data minimisation (ADR-0017) argues against keeping a history that only an evaluation would need.

Non-goals: this ADR changes no code, no issue and no page. It does not change ADR-0017 or ADR-0021, and decides no lawful basis. It does not stop the developer from taking a screenshot or copying a figure. It does not stop the app from evaluating things: a session, a repository, a setup, an instruction file or a harness version may be compared and called better or worse for the work.

Options considered for the form of the rule:

- Leave it in the issue texts. Lost: it is spread out, agents do not read it, and reviewers cannot cite it.
- An amendment to ADR-0017. Lost: ADR-0017 decides whose data the app reads; this decides what the app says about the person who reads it, and an ADR holds one decision. AGENTS.md also says the two hard rules of ADR-0017 change only through an ADR that supersedes it, so a third rule inside it would blur what changes how.
- A new ADR that supersedes ADR-0017 and holds all three rules. Lost: it rewrites an accepted decision that does not change, and moves every reference to ADR-0017 (README, AGENTS.md, the pull request template and the `pr-privacy` check) for no gain.
- A rule in the design system only. Lost: the line also binds metric definitions, storage, recommendations, reports and export, not only the interface.
- A new ground-rule ADR next to ADR-0017. Chosen.

Options considered for where the line is drawn:

- No figure about the developer's own way of working at all. Lost: the purpose of #247 is to show the developer how they work, and their own trends help them.
- The developer's own figures, compared only with their own history, with recommendations as options. Chosen.
- Also comparisons with a norm, such as a published average or a "healthy" range. Lost: a norm the developer did not choose turns a description into a verdict.

Options considered for reports:

- No feature that prints, shares, sends or exports a report or a page; the export of ADR-0021 stays as it is. Chosen.
- Printing or sharing with limits (no names, a note "for own use"). Lost: once a report leaves the app it reads as a performance report, and the limits do not travel with it.
- No limits. Lost for the same reason.

Options considered for figures about the developer's own time (the time between turns):

- Trended and compared like the other figures. Lost: a weekly trend of how fast the developer answers maps the person's pace and breaks.
- Stored, but excluded from every trend and comparison. Lost: it keeps a year of the developer's pace that no feature may use, which data minimisation rules out.
- Shown only inside one session, computed while the transcript exists, and not stored. Chosen.
- Not shown at all. Lost: inside one session the developer's turn is part of where the time went (#256).

Options considered for the label words of a repository (#260, #251):

- "somewhat worse" and "clearly worse". Lost: the words are a verdict, and they do not describe the repository.
- "More friction" and "Much more friction", shown with "vs your median repository", and the signal "Worse ratings" renamed "Friction ratings". Chosen: the words then describe the repository, and the thresholds stay the same.
- Other words of the owner's choice, not a rating level such as "Some friction". Lost: no better words were put forward.

Options considered for a dismissed recommendation (#262):

- Kept only to keep the recommendation hidden and to allow restoring it, never counted, reported or used, and deleted with the other user-entered records. Chosen: #262 has restore, and ADR-0021 already lists dismissed items.
- Not stored at all. Lost: it breaks restore, which #262 has.

Options considered for the colour of the developer's own rating "Hard going":

- It keeps its destructive (red) colour as the developer's own word about a session, and a figure derived from ratings gets no colour (except the repository friction label, item 4). Chosen: it needs no change to the design system.
- Ratings move to the warning colour at most. Lost: it would change the design system (`patterns.md`, `components.md`, `foundations.md` and `components/ui`), and the rating is the developer's own word, not a figure about the person.

Options considered for later measures over git changes (item 8):

- Allowed later, as a measure of the AI efficiency of the agent and the setup only, counting only changes in the developer's own sessions, under a consent kind that an ADR-0021 amendment adds. Chosen.
- Kept out entirely, like delivered work. Lost: it rules out a measure of the agent and the setup that does not evaluate the developer under those limits.

Options considered for blocked time, the time the agent waits for a permission decision (#251):

- Kept as #559 has it, as a cost of the permission setup (A). Lost: a weekly median of the waits trends the developer's decision speed.
- Store and trend only how often the agent waited, which is also the repository signal, and show the waiting time only inside one session without storing it (B). Chosen.
- Treated like user reply time throughout: inside one session only, with no repository signal (C). Lost: it drops a real setup signal, how often the setup stops the agent.
- The waiting time stored, but never cut by week (D). Lost: it still keeps a cross-session record of decision time, and the repository signal stays a median of the developer's reaction time.

Blocked time, the time the agent waits for a permission decision, mixes two things. How often the agent has to wait follows the permission setup. How long it waits is mostly how fast the developer decided, or whether they were away; the transcripts do not say who decided. The count is therefore treated as a property of the setup, and the duration as the developer's own time.

Options considered for enforcement:

- Text and review: an AGENTS.md rule with stop-and-ask, a README line, a pull request template line, the design-system wording, and a review of the planned issues. Chosen.
- Also a CI check that the template line is ticked. Deferred: a ticked box proves nothing about framing, as the ADR-0017 amendment says of its own check.
- A CI word list on interface text. Lost: framing is not a list of words, and a word list misfires on legitimate text such as an error message.

## Solution (Decision)

**Relation to ADR-0017: a new ground rule next to it.** ADR-0017 stays as it is. This rule changes only through a new ADR that supersedes this one.

What we will do:

1. **The ground rule.** Session Insights helps the developer work better with AI agents and never evaluates the developer. It describes sessions, repositories, the setup (context, instructions, permissions, tools) and the harness. The rule applies to every metric, label, page, empty state, recommendation, report, summary, notification, export and doc of the app, to every child of #247 and #41, and to every later feature.
2. **What counts as evaluating the developer** (never done, also not as an option or behind a flag):
   - a score, grade, level or rank of the person, or an index that combines figures into one number about the person (productivity, performance, efficiency or quality of the developer);
   - a comparison with other people (ADR-0017), or with a norm the developer did not choose, such as a benchmark, an average of others or a "healthy" range;
   - targets, quotas or goals that the app sets, streaks, badges, achievements or other gamification;
   - framing a figure as good or bad behaviour of the person ("you corrected the agent too often", "you were slow to reply") instead of as a property of the session, the setup, the repository or the harness;
   - an aggregated view of when and how long the developer works or answers: a time-of-day distribution, hours per day or week, breaks, or a trend of the developer's pace (reply time or decision time at permission prompts) across sessions. What stays allowed: a session's own timestamps and activity windows, and counts of sessions used to find or describe them (the Sessions list, "Sessions active" on Home, "agents right now");
   - anything made to show the developer's work to someone else: a page, a print layout or a file that reads as a performance report.
3. **What stays allowed:**
   - The developer's own figures and trends, compared only with their own history (their own median), with unit, basis and sample, as "Honest metrics" says. A comparison of a figure about the developer's way of working is shown as a signed difference with its basis ("↑ 0.4 vs your median, 12 sessions") and has no status colour and no "better" or "worse", because no such figure has a better direction.
   - Labels and warnings about a property of the setup or a repository, as `docs/metrics.md` defines them (for example the tool failure rate and the allowance, and, as pull request #559 proposes it, the repository friction label at warning level).
   - Minimums, thresholds and floors that `docs/metrics.md` defines to decide whether a figure, a comparison or a label is shown. They are never shown as a target or a value the developer should reach.
   - Recommendations, phrased as options with their evidence (metric, value, basis and sample). They name a change to the setup or to a way of working, never a fault of the person. The developer can dismiss a recommendation with no consequence: a dismissal is kept only to keep the recommendation hidden and to allow restoring it, is deleted with the other user-entered records (ADR-0021), and is never counted, reported, summarised or used as evidence.
   - Effect measurement of a change the developer chose to apply, reported about the change ("after the instructions file was added, corrections per 10 prompts went from 2.1 to 1.4, 9 sessions"), never about the person.
   - Repository labels that are built partly from the developer's own corrections, ratings and interruptions, and from how often the agent waited at permission prompts. They describe the repository against the developer's other repositories, and use the developer's input and actions as evidence about the repository.
4. **Self-rated data.** Effort ratings, findings and end-of-session reports are the developer's own notes. They are shown in the developer's own words and may be used as evidence about sessions, repositories and changes. They are never turned into a score, grade or index of the developer, and an unrated session is never counted (as "Honest metrics" already says). A rating keeps its own colour in the design system, because it is the developer's own word about a session. A figure derived from ratings has no status colour, except the repository friction label of item 3, at warning level at most.
5. **The developer's own time.** A figure that measures the developer's own time or pace is shown only inside one session, as part of where that session's time went. Examples are user reply time and the duration of the waits at permission prompts. Such a figure is computed while the transcript exists and is not stored. Inside the session it may have its own median and p90, once the session has at least 5 prompts with a value. It is never trended, compared with other sessions or a median of them, or used in a label, a recommendation or a report. How often the agent had to wait for a permission decision is a property of the permission setup, not of the developer. That count may be stored, compared with the developer's own median and used as a repository signal, like the other setup figures.
6. **Wording.** Labels, empty states, report summaries and recommendation texts are neutral and about the work setup:
   - When the text describes friction or a problem, the subject is the session, the repository, the setup or the harness, not the developer. "You" is fine for the developer's own actions and choices ("You applied this on 3 Dec").
   - No value words about the person (good, bad, poor, slow, fast, productive, efficient, better or worse at something). A value word about a property of the setup appears only as a label that `docs/metrics.md` defines.
   - An empty state says what is missing, never that the developer did too little. Naming a missing sample states a fact about the data, also when the sample is rated sessions ("3 of 5 rated sessions"). It is not a request or a target, and it names no action for the developer.
   - A recommendation is an option with evidence, never an instruction or a target.
   - A report summary describes what happened and where the friction was, names the cause in the setup, and never grades the period.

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

   Where it lives: the rule is here. The per-metric anti-gaming lines are in `docs/metrics.md`. The voice and the do and don't examples go into `docs/design-system/writing.md`, and the opening of "Honest metrics" in `docs/design-system/patterns.md` is aligned with this rule (see Follow-ups).
7. **Reports and export.** The export of ADR-0021 (amendment of #543, decision 8) stays as it is. It is the developer's right of access and portability: a copy of the developer's own records as plain JSON, which adds no summary, score or layout of its own. The app offers no feature that prints, shares, sends, publishes or exports a report or a page as a document: no print layout, PDF, image, share link, e-mail or "copy as text" for a report. Reports (#263) are read in the app.
8. **Later measures.** Tokens set against local git changes (code changed, rewrites over time) may come later, as a measure of AI efficiency of the agent and the setup only, never of the developer. They may count only changes made in the developer's own sessions, never other authors' commits in a repository's history (ADR-0017). They are stored only under a consent kind that a later amendment of ADR-0021 adds; none exists today. They need their own issue and their own definition in `docs/metrics.md`. Delivered work in any form stays out: work items, story points, sprints, releases, merged pull requests, and commits or lines counted as output.
9. **Enforcement.** After this ADR is accepted:
   - `AGENTS.md` gets this rule as a hard rule next to the ADR-0017 rules, including that a request which needs evaluating the developer is a stop-and-ask for the owner.
   - The README gets a line next to "Nobody else is in it".
   - The pull request template gets a Scope notes line that starts with `- [ ] Help, never evaluate (ADR-0029):`. It must not start with the privacy prefix of ADR-0017, which the `pr-privacy` check requires exactly once.
   - Reviewers treat a breach as a blocker finding.
10. **Planned features checked against the rule.** This ADR's pull request does not edit these issues; the owner decides.

    | Issue | Verdict | Change it needs |
    |---|---|---|
    | #373 Working style | needs a change | Cards compare with the user's median as a signed difference with basis and sample, with no status colour and no "better" or "worse" word. No score, target or streak. No card for user reply time or for the time at permission prompts. "Parallel tasks against effort" is shown as a description, with no advice in the card. Card titles, empty states and info dialogs follow item 6. |
    | #251 Metric definitions (pull request #559) | needs a change | The comparison rule says that a developer-insights comparison has no colour, also above the minimum. User reply time is per session only and not stored. For blocked time, the count of permission waits is the stored figure and the repository signal, and the duration is per session only. The effort-rating anti-gaming line drops "improve the share". The repository label words describe the repository ("More friction", "Much more friction"). Floors are never shown as targets. |
    | #256 Parallel work and time | needs a change | Parallel work per hour counts repositories only, not branches: branch names often carry work-item ids or task titles, which would tie the view to delivered work (item 8), and the view does not need them. It is computed at read time and not stored, and is shown only as the week's median and maximum, with no time-of-day view. "User's turn" and the time at permission prompts are shown only inside one session. |
    | #262 Recommendations | needs a change | Scope "you" means the developer's setup and way of working. A recommendation is an option with evidence that names a change to the setup. A dismissal has no consequence (item 3). Effect results are reported about the change, never about the person. No targets. |
    | #263 Reports | needs a change | Summaries describe sessions, repositories and the setup: no grade, score, rank, productivity statement or comparison with a norm. The summary prompt carries the wording of item 6. Printing, sharing and exporting reports are ruled out by item 7 for good, not only for this issue. |
    | #260 Repository labels | needs a change | The label words describe the repository ("More friction", "Much more friction"). The main cause names a property of the repository or its setup. The developer's own corrections and ratings are used only as evidence about the repository. |
    | #257 Effort rating | fits as is | Ratings, findings and end-of-session reports stay the developer's own notes. Item 4 already rules out turning them into a score. |

    Already defined or shipped features also fit as they are: Home's "Sessions active (last 7 days)" against the 7 days before (a count of the developer's own sessions, with its basis, and no colour), and the metrics of "Usage metrics over time" in `docs/metrics.md` (#68): tokens, model use, cache-read share, the tool, hook and permission-denial rates, turns per session, agent and skill use, harness-in-effect share and cost. They describe usage, tools and the setup. None of them is a score of the developer or a view of working hours.

What we will not do:

- Build anything in item 2, also not as an option, a setting or behind a flag.
- Edit the listed issues, a page or the design system in this ADR's pull request.
- Change ADR-0017 or ADR-0021.
- Check wording with a CI word list.

## Consequences (Results)

Positive:

- The line is written where people and agents read it, and reviewers can cite it.
- Figures about the developer's own work keep their use (seeing how one works) without becoming a verdict, and the planned features get a concrete check.
- Less personal data is kept: no stored history of the developer's own pace.

Negative:

- Some views are ruled out: a trend of the developer's own reply time or of the time at permission prompts, streaks and targets, and printable or shareable reports.
- Framing is judgement. The rule is text and review, not a CI check, so a framing can slip through.
- Several issues and the metric definitions of #251 need edits, and the design system needs a change to its opening sentence of "Honest metrics" and to its writing examples.
- The app cannot stop a developer from taking a screenshot of their own figures and showing it to someone; it only does not invite that.

Follow-ups:

- Add the rule to `AGENTS.md` and the README. In `AGENTS.md`, also reword the sentence "These two rules ... change only through a new ADR that supersedes ADR-0017", so that each hard rule names the ADR it changes through. Add the template line, align "Honest metrics" in `docs/design-system/patterns.md`, and add the do and don't examples to `docs/design-system/writing.md`. Owner: the repository owner. Trigger: this ADR is accepted.
- Apply the changes in the table of item 10. Owner: the repository owner, per issue. Trigger: this ADR is accepted. The one exception is #251. The owner approved its text changes explicitly on 2026-12-20, and this ADR's pull request records them: the changes that follow the owner's answers on user reply time, blocked time and the label words, and the changes that apply in every case (no colour, badge or "better" or "worse" on a developer-insights comparison, also above the minimum; a sentence in the intro that these figures describe sessions, repositories and the setup; an effort-rating anti-gaming line with no "improve the share"; and floors that are never targets). Pull request #559 takes them in its own review before this ADR is accepted and cites the owner's decision, not this ADR. Once it merges, the interface follows them, because it follows `docs/metrics.md` and nothing else. If this ADR changes before acceptance, `docs/metrics.md` follows in a small pull request.
- The `prompt-records` consent of the ADR-0021 amendment names user reply time per prompt as an example. While reply time and the duration of permission waits are not stored, that consent's text must not name them. Owner: whoever builds the `prompt-records` consent screen. Trigger: that screen.
- CI does not check the template line for now. Owner: the repository owner. Trigger: the first pull request that breaks this rule, or an owner decision before then.
- Later measures over git changes (item 8). Owner: the repository owner. Trigger: an issue that proposes them; it needs an amendment of ADR-0021 with a consent kind first.
