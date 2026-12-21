# Privacy review of the usage history feature: findings (#555, first release of #69)

> **AI-assisted review, not a privacy officer or lawyer.**
>
> This file holds section 4 of [`privacy-review.md`](privacy-review.md), version 2, split off only because of its length. Performed by Claude (Anthropic), model Claude Opus 5.5, acting as an AI agent, on 2026-12-20, at repository commit `a3c24ec`. This is **not legal advice** and not a review by a data protection officer, privacy officer or lawyer. It does not say that the lawful basis is sufficient or that the app is GDPR-compliant. Version 2 incorporates the independent AI second review in [`second-review.md`](second-review.md). Scope, method, summary, checklists, limitations and sources are in `privacy-review.md`.

---

## 4. Findings per point

### Point 1 – Who is the controller, and does the GDPR apply at all

**What the design says.** ADR-0021 item 8: "Who the controller is has not been assessed." The amendment of 2026-12-19 keeps "Who the controller is. > TODO: confirm" under "Open points" and makes it a gate item; the amendment of 2026-12-20 repeats it. ADR-0021 amendment decision 4 and #549 require texts saying the data stays on the user's computer and is not sent anywhere. The app is loopback-only and reads the running user's own transcripts (ADR-0017). At `a3c24ec` its only HTTP client is the update check (`apps/backend/src/Infrastructure/Updates/AppUpdates.cs`, registered in `DependencyInjection.cs`; no other `HttpClient` or `HttpRequestMessage` in `apps/backend/src`). The project is built privately by a single developer; its users are developers who may run it on work machines and on customer projects.

**Assessment.**

*Household exemption.* The GDPR does not apply to processing "by a natural person in the course of a purely personal or household activity" (GDPR Art. 2(2)(c)). Recital 18 limits this to activity with no connection to a professional or commercial activity (this phrase was not echoed word for word by the fetch tool; the recital's other sentences were). The CJEU reads the exemption strictly: it does not cover activity "directed outwards from the private setting" (C-25/17, *Jehovan todistajat*, para. 44). On these sources, a developer who runs the app on a private machine for private projects is most likely within the exemption; the consent design is then a commitment of ADR-0017, not a legal duty. A developer who runs it on a work machine about work sessions has a professional connection, so the exemption most likely does **not** apply.

*The user at work.* EDPB 07/2020 says processing by employees is presumed to take place under the organisation's control, but an employee who uses data for their own purposes beyond the employer's activities may become a controller (EDPB 07/2020, paras. 19 and 88). If the developer installs the app on their own initiative for their own insight, the better reading is that the developer, not the employer, determines purposes and means. Whether a person who processes only their own personal data has GDPR obligations towards themselves was not settled by any source fetched: **open**.

*The employer.* If the employer requires or organises the use (installs it, tells staff to use it, collects exports, or reads the files on a managed machine, F21), the employer exerts influence over the processing for its own purposes, which is the test for being a controller (C-40/17, *Fashion ID*, para. 68; C-25/17, para. 68). Access to the data is not needed (C-40/17 para. 69; C-210/16, *Wirtschaftsakademie*, para. 38; EDPB 07/2020 paras. 45 and 56). A customer that provides the machine and organises the use is in the same position. Controller status is factual and "is not negotiable" (EDPB 07/2020 para. 12), so the app cannot exclude it by text.

*The app author.* The author ships software that runs only on the user's machine, receives no usage history, has no access, and the project pursues no purpose of its own with the data (no telemetry; README "What goes over the network by itself"). Factors for "not a controller": the CJEU test asks for influence over processing for one's own purposes (C-40/17 para. 68), and a party is a controller only for the operations whose purposes and means it determines (C-40/17 para. 74); EDPB 07/2020 says common infrastructure does not always create joint control (para. 68), and footnote 29 treats a tool provider as a joint controller only if the criteria are met. Recital 18's last sentence, that the GDPR still applies to controllers or processors that provide the means for household processing, does not change this: it does not make a provider of means a controller; it applies only to one that already is a controller or processor on the usual test. Factors against: the author fixes the essential means, which data items are stored and the default retention, which EDPB 07/2020 calls "closely linked to the purpose and the scope" (para. 40); and C-25/17 found joint control for an organisation that organised, coordinated and encouraged processing without access (paras. 69 and 73). No source fetched addresses a vendor of purely local software with no data flow at all. On the sources read, **the better view is that the author is not a controller of the usage history, but this is not settled**. Recital 78 encourages producers of applications to take data protection into account when designing them, which ADR-0017 already does.

*Consequences for texts and docs.* The texts cannot name a controller with contact details as a privacy notice would, because who it is depends on the user's situation. What they can say truthfully: the data stays on this computer; Session Insights sends it nowhere and its makers do not receive it; for work use, the employer's rules may apply and the employer may be able to read the files (F21). A text that names the author as controller would be inaccurate on the view above; a text that names nobody leaves the consent less informed (EDPB 05/2020 para. 64 lists the controller's identity as minimum content; Recital 42 says the data subject should know at least the controller's identity).

**Severity: BLOCKING (F2).** The ADR-0021 gate text keeps the point "> TODO: confirm" until the outcome is recorded but does not forbid merging with it open; the reason to block is that the texts of F1 cannot be finished without a position. Recording a position does not require a legal determination.

**Recommendation.**
- Record in an ADR-0021 amendment, as the owner's decision, labelled as resting on this AI-assisted review: (a) the author receives none of the data and does not act as its controller; (b) for private use the household exemption most likely applies; (c) for work use, the user, or an employer or customer that directs the use, can be the controller, and the app gives them tools (local storage, export, Clear, withdraw) but takes no role in their processing; (d) the open question above stays open.
- README and user guide: say this plainly, without claiming compliance (F23).
- Texts: a sentence of the kind "Session Insights sends this nowhere; its makers do not receive it" (testable with F20), and a pointer for work use (F4, F21). Avoid "only you can read it" (F21).

### Point 2 – Is consent a suitable and sufficient basis

**What the design says.** Consent (Art. 6(1)(a)) for `usage-history` and `agent-names`, opt-in, default off, asked at first start, declining equal in prominence, no nagging, app fully usable when declined (ADR-0021 amendment of 2026-12-19, decisions 1, 3, 4; `docs/metrics.md` "Declining"). `agent-names` can be given only while `usage-history` is given and is asked only after "Keep" (#549, #555). Back-fill reads old transcripts only after consent (decision 1). No fallback to legitimate interest after withdrawal (decisions 1 and 11).

**Assessment.**

*Freely given, specific, informed, unambiguous* (Art. 4(11)). Opt-in with default off, no preselection and equal-weight buttons fit Recital 32 ("Silence, pre-ticked boxes or inactivity" are not consent). The app is fully usable without consent, which relates to Art. 7(4). Asking before any storage fits EDPB 05/2020 para. 90. Closing the prompt counts as decline: no blocking issue found on this point. Whether the consent is *informed* depends on the texts (F1) and the controller position (F2).

*Granularity.* `usage-history` bundles several metrics (tokens, tools, hooks, denials, turns, cost) for one purpose: showing the user their own trends. Recital 32 lets consent cover all processing for the same purpose. EDPB 05/2020 asks for a separate opt-in per purpose (paras. 42, 60), and Recital 43 presumes consent not free without separate consent for different operations. Names are a separate consent, asked separately and only after "Keep": no blocking issue found on this point. The purpose statement must say the figures describe usage and never evaluate the user (ADR-0029 item 1).

*The dependency of `agent-names` on `usage-history`.* Names sit on slices of the history (ADR-0008 amendment of #562, "Name rows"), so they have no meaning without it. Withdrawing history withdraws names (#549), which makes withdrawal wider, never narrower, than what the user chose: no blocking issue found. The `usage-history` text must say it (decision 11; #549).

*Back-fill.* The app reads transcripts created before consent: as far back as Claude Code still keeps them (`cleanupPeriodDays`, 30 days by default, changeable by the user) and, for Copilot, to an unknown depth (`docs/metrics.md` "History starts when the store starts"). Storage happens after consent, so the timing of EDPB 05/2020 para. 90 is respected, but the consent is informed about its scope only if the text says that sessions already on the computer are included. Check in section 6.

*Employment context.* EDPB 05/2020 says employees can give free consent to their employer only in exceptional circumstances, where refusing has no adverse consequence (paras. 21–22); WP248 lists employees as vulnerable data subjects because of the power imbalance (criterion 7). In the usage history the consent is asked by the app, not by the employer, and the app gives the employer nothing. But where an employer requires use, collects exports or screenshots, or reads the files on a managed machine (F21), the in-app consent is not a basis for the employer's processing and could not easily be a free one. The design and docs say nothing about this.

*"Sufficient."* By rule of this review, not assessed. On the sources read, no blocking issue was found with consent as the basis for voluntary individual use; whether it is sufficient is not assessed. For employer-directed use, it is likely not the employer's basis.

**Severity.** F4 **SHOULD FIX**. The rest: no blocking issue found.

**Recommendation (F4).**
- User guide and README: "Session Insights is made for your own voluntary use. If your employer or a customer asks you to install it, to share its figures or to send an export, that is their processing, not the app's, and it needs its own legal basis and probably a DPIA (see the AP list, category 'Controle werknemers'). On a computer that your employer manages, its administrators and backup tools can usually read these files."
- Text: one plain sentence that it is the user's own choice and that Session Insights shares nothing with an employer.

### Point 3 – Is the answer-list record in `consents.json` enough to demonstrate consent (Art. 7(1))

**What the design says.** `consents.json` holds per kind an append-only list of answers (`give`, `decline`, `withdraw`), each with `textVersion` and a UTC time; `clearedAt` on `usage-history` (ADR-0021 amendment of 2026-12-20; #549 schema). Every `textVersion` maps to an immutable text (#549; test `ConsentStore_EveryTextVersion_ResolvesToText`). Written via `.tmp` with a user-only ACL (#549).

**Assessment.** Art. 7(1) requires that the controller "be able to demonstrate" consent; EDPB 05/2020 puts the burden of proof on the controller (para. 104), asks for records of how and when consent was obtained and what information was given, and says it would not be sufficient to merely refer to a correct configuration (para. 108). The answer list records when and which version; the immutable texts record what was shown; declines and withdrawals are kept with earlier answers.

Gaps:

- **The `textVersion` does not identify the exact text shown.** The text changes with the folder ("in the folder you configured", decision 9; #549) and, after F3 and F12, carries a confirmation or a sync warning. Different texts would share one `textVersion`. **Gap (F5).**
- If the texts are ever localised, the language is not recorded. Gap, only if localisation is planned (the interface is English only today).
- How consent was obtained (first-start prompt, re-ask, Settings switch) is not recorded; EDPB para. 108 asks for "how". Minor gap.
- The file is editable by the user and not tamper-evident. Since the person who keeps it is the data subject, and on F2 the author is not the controller, this has little practical weight; where an employer is controller, this file is not the employer's proof in any case. NOTE.
- On the position of F2 the record mainly serves the user and the app's own logic (states, salt, watermark). The ADR should say so, so nobody reads it as the author's proof.

**Severity: SHOULD FIX (F5).**

**Recommendation.** Add to each answer a `textVariant` (for example `default-folder`, `configured-folder`, `configured-folder-synchronised`, and whether the F3 confirmation was shown and given) and a `surface` (`first-start`, `re-ask-new-text`, `re-ask-lost-record`, `settings`), and keep an immutable resource per (kind, version, variant). Tests: `ConsentStore_AnswerRecordsTextVariantAndSurface`, `ConsentStore_EveryTextVersionAndVariant_ResolvesToText`. Record no folder path (it can hold a user or customer name).

### Point 4 – Data kept and shown in `new-text-pending` and `new-text-declined`

**What the design says.** A changed text gets a new `textVersion`; the app asks again; while unanswered, writing pauses and data stays; if the user declines, writing stays paused and nothing is deleted (ADR-0021 amendment of 2026-12-19, decision 6; #549 states 5 and 6). Trends show stored series in `given`, `new-text-pending` and `new-text-declined` (#555, owner decisions). A new text never resets the Clear watermark (#549).

**Assessment.** The earlier `give` stands for the earlier text. Pausing writes until the new text is answered is consistent with EDPB 05/2020 para. 90 (new consent when purposes change). Keeping and showing data collected under the earlier consent, within the earlier purpose, rests on that earlier consent: no blocking issue found for `new-text-pending`, as long as the old consent covered keeping and showing.

Two risks for `new-text-declined`:

1. **The user's intent is ambiguous.** A user who answers "no" to an updated consent may believe they stopped the processing, while the data is kept and still shown. If the "no" is in substance a withdrawal, EDPB 05/2020 says processing must stop and data with no other basis should be deleted (paras. 117, 119). **Risk.** For `agent-names` the same applies to stored names (F22).
2. **A text change that fixes a defective earlier text.** If v2 is written because v1 was not sufficient, the earlier consent may not have been informed, and continuing on it is weak. EDPB 05/2020 para. 123 says a controller cannot retrospectively fall back on another basis where consent proved invalid; the design already has no fallback. The design has no rule that tells such a change apart from an editorial one. **Gap.**

**Severity: SHOULD FIX (F6).**

**Recommendation.**
- In the re-ask and at the moment of decline, say plainly: "Your earlier permission still applies to the history already kept. It stays and is still shown. To stop and delete it, switch off usage history", with the withdraw action in the same place (Art. 7(3); EDPB 05/2020 para. 114: same interface).
- Add to the ADR a classification of text changes: *editorial* (meaning unchanged; current design) and *material* (scope widened, or an earlier text found insufficient). For a material change: no trends and no writes until a new `give`; delete offered as an equal choice. Record the class with each text version.
- Tests: `ConsentPrompt_DeclineNewText_ShowsEarlierConsentStillAppliesAndWithdrawInPlace`; `ConsentState_MaterialTextChangeDeclined_NoTrendsShown`.

### Point 5 – Data kept while no consent record can be shown, and names held after a lost record

**What the design says.** A missing or unreadable `consents.json` while data exists means no consent: writing stops, nothing is deleted, the app asks again naming the folder, the months and the size; a decline keeps the data; only Clear or withdraw delete (ADR-0021 amendment of 2026-12-19, decision 5; ADR-0008 amendment of #544, "Consent loss and a declined re-ask"; #549 state 1). Trends are not shown in these states (#555); the storage summary is. A grant after a lost record keeps the Clear watermark and the salt (ADR-0021 decision 7; #549). The re-ask prompt "never sends `withdraw`" (#555). Held names already have their own delete action on the Settings card (#555). After a lost record, `agent-names` has no answers and is "not asked" (#549 state 2); while `agent-names` is not given, a write leaves stored name rows as they are (ADR-0008 amendment of #580), and a decline never deletes (ADR-0008 amendment of #544).

**Assessment.** Under Art. 7(1) and 5(2) the controller must be able to demonstrate consent for data that rests on it. After a lost record there is no demonstration. The design limits the harm: no writes, no trends, data on the user's own machine, the user told what is held and how to delete it. Deleting automatically would also be a risk (data loss through a disk error, not a user choice), so keep-and-ask is a defensible design. Two gaps remain:

- **Duration (F7).** After a decline in the re-ask, the data is kept without a record, without a use, and without an end. Storage limitation keeps data no longer than needed for the purposes (Art. 5(1)(e)); in this state no purpose is served. The delete actions exist on the card; the gap is in the prompt, which offers no delete.
- **Names after an explicit "no" (F22).** If the user keeps history in the re-ask and then explicitly answers **no** to the names question, the stored name rows stay, because a decline never deletes and the writer leaves name rows untouched while `agent-names` is not given. The data is then kept against an explicit refusal of that very kind, with no record of an earlier give. That is stronger than orphan data. The same applies, more weakly, to a `new-text-declined` of `agent-names` (F6).

**Severity: SHOULD FIX (F7), SHOULD FIX (F22).**

**Recommendation.**
- F7: in the lost-record re-ask, offer three equal choices: "Keep and continue" (give), "Keep, but do not update" (decline) and "Delete the stored history" (withdraw, with the counts). The prompt still asks once. Or, at least: after a decline, show on the card (muted, neutral) that history is held without a consent record, next to the existing delete actions. Record the choice in the ADR as the owner's answer to the open point of decision 5.
- F22: when names are already stored, the names question in a lost-record re-ask (and in a new-text re-ask of `agent-names`) says so, and offers "Delete the stored names" as an equal choice next to "Keep" and "No".
- Tests: `Reask_AfterLostRecord_OffersDeleteAsEqualChoice`, `Reask_AfterLostRecord_NamesStored_NamesQuestionOffersDelete`, `Card_LostRecordDeclined_ShowsHeldWithoutRecordAndDelete`, plus `Reask_AfterUnreadableOrMissing_DeclineKeepsData` (#549).

### Point 6 – Consent files renamed aside (`consents.unreadable-*.json`)

**What the design says.** An unreadable `consents.json` is renamed aside with the same ACL, kept until a withdrawal of `usage-history` deletes it; no separate delete action; the user can delete it by hand; it is listed and exported; the card says that the copy is kept and that withdrawing deletes it (#549; ADR-0008 amendment of #562, "The withdrawal of `usage-history`"; #555).

**Assessment.** The copy holds only earlier consent answers: low-sensitivity data about the user's own choices, kept as possible evidence of an earlier consent (Art. 7(1)). It is listed, explained and deleted by the withdrawal: no blocking issue found. Small risk: a user who never withdraws keeps the copy indefinitely, and in a configured data root it survives uninstall (F9).

**Severity: NOTE (F8).**

**Recommendation.** Keep as designed. Mention the copy in the uninstall note of F9. Consider letting the later Delete all remove it.

### Point 7 – Retention of `consents.json`

**What the design says.** In #69 the application never deletes `consents.json`; it is kept until uninstall; the uninstaller removes the default data folder; a configured data root is not removed, so `consents.json` and the aside copies stay until the user deletes them (> TODO: confirm) (ADR-0021 amendment of 2026-12-20; ADR-0008 amendment of #562).

**Assessment.** Keeping the record after a withdrawal serves proof (EDPB 05/2020 para. 107 allows keeping proof of consent after processing ends, but no longer than strictly necessary for compliance with a legal obligation or for the establishment, exercise or defence of legal claims, Art. 17(3)(b) and (e)) and avoids asking again a user who said no (ADR-0021 decision 4). The file is small: no blocking issue found for the default folder.

The configured-root case is wider than `consents.json`. The ADR-0008 amendment of #562 says a configured data root "is not removed by the uninstaller". The data root also holds `snapshots/`. Unless the uninstaller deletes `snapshots/` separately (no document says so), **the usage history itself survives uninstall** in a configured root, while README says "Uninstalling deletes the whole folder" and "uninstall and it's all gone". That would be untrue for these users (Art. 12(1); Art. 5(1)(a)). The design is ambiguous here; this review does not guess which way the implementation goes.

**Severity: SHOULD FIX (F9).**

**Recommendation.**
- Decide and record what uninstall does in a configured root: either delete `snapshots/`, `consents.json`, the aside copies, `snapshots.lock` and markers (only those named files, never the whole configured folder), or leave them and tell the user at uninstall which files stay and where.
- README and user guide: state the configured-root exception.
- Test: an installer test or a release check, for example `Uninstall_ConfiguredDataRoot_RemovesOrListsUsageHistoryFiles`.

### Point 8 – `session-total` rows under `usage-history`

**What the design says.** Copilot premium requests, nano-AIU and per-model totals are one `session-total:<kind>` row per session, covered by `usage-history`, not one of the unstored per-session records of ADR-0021 item 4 (ADR-0008 amendments of #544 "Session totals" and #562 "Session totals and the history consent"). Day = session start. After a Clear, only for sessions that started at or after the watermark (#544).

**Assessment.** They are metric contributions of the same purpose as the slices, and the text must name "token and cost figures" (`docs/metrics.md`, "What the consent texts must say", item 3). They are cost counts about tool use, not delivered work (ADR-0008 "Delivered work is retired"; ADR-0029 item 8). No blocking issue found, provided the text names cost and premium-request figures per session.

**Severity: NOTE (F10).**

**Recommendation.** In the text: "token counts and cost figures (estimated dollars or Copilot premium requests), per session and per day". Section 6 item.

### Point 9 – Art. 13 completeness (texts, README, user guide)

**What the design says.** Decisions 4, 9 and 11 of the ADR-0021 amendment list what each text says (local storage in the user folder or the configured folder; not sent anywhere; own sessions; no prompts, answers, contents or paths; off and delete in one action; coverage, use, consequence of granting and of not granting; names withdrawn with history). #555 updates README "What is stored" and the GDPR bullets, the user guide and the API contract. The current README ("What is stored, and for how long", "GDPR (or AVG, if you're Dutch)") lists no usage history yet.

**Assessment.** Art. 13 information is owed by a controller (Art. 13(1)). On F2 the user (or an employer) is the controller, and Art. 13(4) disapplies the duty where the data subject already has the information, so Art. 13 may not strictly bind the app. But the same items make the consent *informed* (Art. 4(11); Art. 7(3) on informing about withdrawal before consent; EDPB 05/2020 para. 64), and ADR-0017 commits to transparency. Measured against Art. 13(1)–(2) and EDPB 05/2020 para. 64, the planned requirements cover purpose, data categories, location, no recipients, withdrawal and deletion. **Missing:**

- who is responsible, and that Session Insights sends nothing to anyone, its makers included (Art. 13(1)(a), Recital 42; F2);
- the legal basis named as consent (Art. 13(1)(c)), at least in the user guide;
- the retention criterion: kept until you Clear or switch it off, with no time limit (Art. 13(2)(a)); and that back-fill includes sessions already on the computer, as far back as the CLIs still keep them;
- the rights in plain words: see (export), delete (Clear, switch off), take with you (export) (Art. 13(2)(b)); no "object" (F26);
- the right to withdraw "at any time" (Art. 13(2)(c), Art. 7(3));
- that the files are plain readable text, readable by programs that run as the user and, on a managed computer, by its administrators and backup tools (F21); that the project id is hashed (pseudonymous), not anonymous (F19);
- the synchronised and configured folder consequences (F12, F9);
- the supervisory-authority right (Art. 13(2)(d)) fits poorly when the user is the controller; for work use, a pointer to the employer's privacy contact is more useful. Owner choice.

Layering: WP260 describes a layered approach in a digital context (para. 35) in which the first layer gives the purposes, the controller's identity and the rights, and flags the processing with the most impact or that a person might not expect (para. 36), and it asks to avoid vague words such as "may", "some", "often" and "possible" (para. 13). Changes must be communicated actively, separately from other content, before they take effect (paras. 29–31), which decision 6 already does. A two-layer form fits: the prompt (short) with a link to a user-guide section (full). Plain language also means no internal terms in the interface (F27).

README: the current GDPR bullets say "Deletion: delete a file, or uninstall and it's all gone" and "Access and portability: ... ordinary files in your own folder". With usage history these become incomplete (export, Clear, withdraw; F9), and their present-tense framing under "Full GDPR compliance is a ground rule" can read as a statement of compliance once extended to usage history (F23).

**Severity: SHOULD FIX (F11)**; the text part is covered by F1.

**Recommendation.** Apply the items above to the text requirements of #549 and to the README and user-guide changes of #555; section 6 turns them into checks.

**F23 – Compliance wording in the README and user guide (SHOULD FIX).** The ADR-0021 gate requires that the amendment and the pull request do not claim that the basis is sufficient, and #555 rewrites README "What is stored" and the GDPR bullets in that same pull request. Recommendation: in the usage-history parts, describe what the app does and which rights tools exist; keep "ground rule" as a design rule of the project; add no wording such as "compliant", "meets the GDPR", "lawful" or "GDPR-proof". Check in section 5.

**F27 – Plain language (NOTE).** The design documents use internal terms that can leak into the interface: "project key" (#555, "Start a new project key"), "salt", "watermark", "text version", "consent kind", "held sessions". Art. 12(1) asks for clear and plain language. Recommendation: none of these terms in the prompt or the card; "Start a new project key" explained in one plain sentence about what it does to per-project history (a visible break). Whether a Dutch version is needed is an owner choice, not assessed.

### Point 10 – Whose sessions the folders hold; own sessions only (ADR-0017)

**What the design says.** ADR-0017: only the running user's own sessions are read. #549 adds folder flags: "a configured source root or config folder; a process user other than the owner of the source folders. The last two guard the own-sessions rule of ADR-0017." #555 shows "the folder warnings (configured folder, synchronised folder, configured source or config folder, other process user)" on the Settings card, not in the prompt. Code at `a3c24ec`: `SessionInsightsOptions` has `ClaudeRoot`, `CopilotRoot`, `ClaudeConfigDir` and `CopilotHome`; the comment on `ClaudeConfigDir` reads "so a service account reuses another user's Claude config and login"; `ResolveClaudeRoot()` derives the transcript folder from that config folder unless `ClaudeRoot` is set; `ResolveClaudeConfigDir()` and `ResolveCopilotHome()` also take the `CLAUDE_CONFIG_DIR` and `COPILOT_HOME` environment variables. `docs/api-contract.md` confirms that session discovery follows the configured homes.

**Assessment.** Consent is given by people, not by accounts. Art. 4(11) speaks of an indication of the data subject's wishes, and Art. 6(1)(a) requires that the data subject has given consent. In the usual service-account setup, the person who clicks "Keep" in the dashboard is the developer whose sessions are read, so the account difference alone is not the defect. **The defect is that the app cannot establish whether the person who gives consent is the person whose sessions the folders hold.** A configured or inherited source or config folder can point at a shared or terminal-server folder, another person's profile, or a folder holding several people's sessions. In those cases another person's usage history could be stored on a consent that person never gave, against ADR-0017 ("never reads, collects or analyses other people's session transcripts") and against the text claim "your own sessions only" (#549), which would be unverified exactly where it matters. A warning on the Settings card comes after the consent and does not stop writing.

Side effect on access: when the process account is not the developer, the data root defaults to the process account's `%LOCALAPPDATA%` (`ResolveDataRoot()`), and `UserOnlyFolderAccess.cs` gives full control to that account only and removes inherited rules. The data subject may then be unable to open their own files and keeps access only through the dashboard's export. That matters for Art. 15 and for any text claim that the files are "plain readable files in your own user folder".

Flag definition: #549 speaks of "a configured source root or config folder" without saying whether an inherited `CLAUDE_CONFIG_DIR` or `COPILOT_HOME`, which developers often set for their own use, counts. A flag that is nearly always on trains users to tick the box; one that is easy to bypass protects nothing.

**Severity: BLOCKING (F3).**

**Recommendation.**
- Define the flags in #549, including how inherited environment variables are treated (for example: raised when the resolved source folder is not under the process user's profile, or its owner differs from the process user).
- While a flag is raised, the consent prompt (first start and re-asks) shows the warning in the prompt and asks for an explicit confirmation: "The session folders Session Insights reads belong to me and hold only my own sessions." The box is not pre-ticked and not bundled with "Keep" (Recital 32; EDPB 05/2020 para. 42); it is a factual confirmation, worded as one, not a second consent. `give` is refused without it (`409`), and the confirmation is recorded with the answer (F5).
- If a flag appears after consent (a configuration change), writing pauses until the confirmation is given.
- Docs: the service-account setup is only for reading your own sessions under another account of yours; in that setup the files sit in the other account's folder and you reach them through Export.
- Tests: `ConsentPut_GiveWhileProcessUserDiffers_WithoutConfirmation_409`, `ConsentPrompt_FlagRaised_ShowsWarningAndUntickedConfirmation`, `Writer_FlagRaisedAfterGrant_PausesUntilConfirmed`, a test for the chosen rule on inherited variables (for example `FolderFlag_InheritedConfigDirUnderOwnProfile_NotRaised`), alongside `FolderFlag_ProcessUserDiffersFromSourceOwner_Raised` and `FolderFlag_SourceRootOrConfigDirConfigured_Raised` (#549).

### Point 11 – Art. 35 screening: is a DPIA required

**What the design says.** No DPIA in any document. ADR-0029 rules out scores, rankings, targets and aggregated views of working time (item 2), and shareable reports (item 7).

**Assessment.** A DPIA is required for processing "likely to result in a high risk" (Art. 35(1)), always in the cases of Art. 35(3), and for the kinds on the supervisory authority's list (Art. 35(4)). The duty is the controller's.

- *Art. 35(3):* (a) systematic and extensive evaluation with legal or similarly significant effects: no; ADR-0029 rules out evaluation. (b) special categories on a large scale: none are intended to be stored (ADR-0008 "Never stored", amended); free-form names could in rare cases reveal one (F24), but not on a large scale. (c) public area monitoring: no.
- *WP248 criteria* (in most cases meeting two criteria requires a DPIA), for **voluntary individual use**: evaluation or scoring: no (ADR-0029); automated decisions: no; systematic monitoring: the app records the user's own tool activity per day, for the user only, so at most weakly; sensitive or highly personal data: not intended (F24); large scale: no; matching datasets: no; vulnerable data subjects: no counterparty; innovative technology: arguably no; preventing a right or service: no. Result: **at most one weak criterion; on this screening a DPIA is not indicated.**
- *AP list* (Staatscourant 2019, 64418): category 11, "Controle werknemers", covers large-scale processing and/or systematic monitoring of employees' activities, with examples such as e-mail and internet monitoring. An **employer that deploys the app, collects its figures or exports, or reads its files on managed machines** (F21) to watch employees' AI use would fall within or very near that category. WP248 gives systematic monitoring of employees' workstation activity as an example matching the criteria of systematic monitoring and vulnerable data subjects (the "DPIA required" column of that example was not read back by the fetch tool). Category 15, "Profilering", covers systematic and extensive evaluation of personal aspects such as job performance. Both duties would be the employer's, not the app author's.

**Severity: NOTE (F16).**

**Recommendation.** Record this screening in the ADR-0021 amendment of F2. In the user guide, tell employers that the app is not designed for monitoring staff, that such use is their own processing, and that it likely needs a DPIA under the AP list (category 11) and, where applicable, the works council (not assessed here).

### Point 12 – Other findings

#### 12a – Art. 32 and the synchronised folder (F12, SHOULD FIX)

**Design.** Plain-text JSON-lines, not encrypted (ADR-0021 decision 4; `docs/metrics.md`); user-only ACL on `snapshots/` (exists at `a3c24ec`: `UserOnlyFolderAccess.cs`, tests `MonthFile_AfterRewrite_StillUserOnly`, `Acl_CannotBeSet_NothingWrittenAndStateReported`, `Store_FolderCannotBeRestricted_NothingWrittenAndStateReported`) and on `consents.json` (#549). The app warns when the data root looks synchronised (OneDrive variables, `Dropbox`, `Google Drive`, `iCloudDrive`, `Box`), on the card (#549, #555).

**Assessment.** Art. 32(1) asks for measures appropriate to the risk, naming pseudonymisation and encryption as examples; that assessment belongs to the controller. No blocking issue was found with a user-only ACL and no encryption for this data. The gap is the synchronised case: a sync client uploads the files to a cloud service, so "your usage history is not sent anywhere" (decision 4) is no longer true in effect, the ACL does not travel with the copy, and deleted files can stay in the service's recycle bin. Since the warning is on the card, not in the prompt, a user can consent to a text that is untrue for them.

**Recommendation.** When the synchronised flag is raised, the prompt uses a text variant that says so ("This folder is synchronised by [service]; your sync client copies these files to its cloud. Session Insights itself sends nothing."), recorded as a `textVariant` (F5). Test: `ConsentTexts_SynchronisedDataRoot_UsesSynchronisedForm`.

#### 12b – Minimisation of names (F13, SHOULD FIX)

**Design.** `agent-names` stores skill, agent, subagent and plugin names with "no allowlist" (ADR-0021 amendment decision 3; ADR-0008 amendment of #544 "Carve-out").

**Assessment.** Built-in and marketplace names are harmless. Custom agents, skills and plugins are named by users and may carry a customer name, a project code name or a colleague's name; ADR-0021 itself recognised that a repository name "can still be personal or confidential (a customer name)" ("Privacy options"). A name can also, in rare cases, reveal a special category of the user or a third party, for example a skill named after a medical condition or a faith community project (F24). Art. 5(1)(c) limits data to what is necessary; the user's consent cannot cover a third party named in such a name (the same unsettled point as ADR-0021 follow-up (2) for free text). Risk is modest because the data stays local, but it grows with export (F14) and with administrator access (F21).

**Recommendation.** The `agent-names` text says that names are stored exactly as written, including names of the user's own custom agents and skills, and advises against names that hold personal or customer names, or health, religious or similar terms. Optional (owner choice): store names of built-in and installed-marketplace items as is and a salted hash for others (an option already considered and not chosen, `docs/metrics.md` "Name fields"; this review notes the trade-off, it does not overrule the owner).

#### 12c – Export, access and portability (F14, SHOULD FIX; F14c, NOTE)

**Design.** Export writes the user's own records as one plain JSON file, saved where the user chooses, with a note that it is a copy the app cannot protect (ADR-0021 amendment decision 8; #555). Aside consent copies are exported (ADR-0008 amendment of #562). ADR-0029 item 7: export is the right of access and portability, with no summary or layout.

**Assessment (F14).** Art. 15(3) gives a right to a copy of the personal data and Art. 20(1) applies to consent-based, automated processing; the export serves both. Gaps: (a) it is not stated that `consents.json` (the user's own consent answers) is in the export; it is personal data about the user. (b) Whether the salt is exported is not stated; with the salt, anyone who gets the file can test guessed project paths against `projectHash` (`ProjectHasher.cs`: HMAC-SHA256 of the normalised path, keyed with the salt), and guessing common paths is easy.

**Recommendation (F14).** Include the consent record in the export; exclude the salt (state it in `docs/api-contract.md`). Tests: `Export_IncludesConsentAnswers`, `Export_ExcludesSalt`.

**F14c (NOTE).** Rows carry a local `day` only, with no time of day (`ContributionRecord.cs`: `Day` is a `DateOnly`), so an export shows on which days AI was used and how much, not working hours. ADR-0029 item 2 forbids aggregated views of when and how long the developer works, and item 10 says the "Usage metrics over time" metrics fit as they are. Still, an employer that obtains an export could read days of use from it. Recommendation: extend the export note: "This file shows on which days you used AI and how much. It is meant for you."

#### 12d – ePrivacy Art. 5(3) and Telecommunicatiewet art. 11.7a (F15, NOTE)

**Assessment.** Art. 5(3) of the ePrivacy Directive requires consent for **storing** information in, or **gaining access** to information stored in, a user's terminal equipment, with exceptions for transmission and for what is strictly necessary for a service the user explicitly requested.

- *Gaining access:* EDPB Guidelines 2/2023 say that local applications that use information strictly inside the device do not gain access as long as the information does not leave the device, while sending it or a derivation of it to another party is gaining access (paras. 44 and 53). The usage history is read locally and sent nowhere.
- *Storing:* para. 36 treats storage caused by software instructions as covered "regardless of who created or installed" the software, while para. 39 puts storage by the user or subscriber themselves outside the scope. A local app that the user installed, and that stores on the user's own instruction after an in-app consent, sits closest to para. 39, but this edge is **open**. The consent is obtained in any case.
- *Telecommunicatiewet art. 11.7a(1)*, paraphrased from the fetched page: storing or accessing information on a user's equipment through an electronic communications network is allowed only with clear and complete information under the GDPR and the user's consent; lid 3 has exceptions for communication and for what is strictly necessary for a requested service. The exact wording of lid 1 could not be verified word for word (a second fetch failed). On the paraphrase, local storing and reading without a network does not fall under it.

The update check sends a request to GitHub but is not used to read stored user information (README "What goes over the network by itself"); not assessed further. A future feature that sends any derived figure off the machine needs a new assessment.

#### 12e – Withdrawal as easy as giving (F17, NOTE)

**Design.** Giving: one click "Keep" in the prompt, or switch on in the card. Withdrawing: switch off, then an inline confirmation with counts, size and "cannot be undone" (#555).

**Assessment.** Art. 7(3): withdrawal as easy as giving; EDPB 05/2020 paras. 113–114: same interface, no extra burden. Same screen and no extra channel; the confirmation guards an irreversible delete. No blocking issue found, provided the confirmation stays one step (no typing, no delay).

#### 12f – Retention of metric rows (F18, NOTE)

**Design.** Kept until cleared or withdrawn, no time limit (ADR-0008 "Retention policy"; ADR-0021 item 4; name files follow, ADR-0008 amendment of #562).

**Assessment.** Art. 5(1)(e) and Art. 13(2)(a) allow criteria instead of a period; the purpose (history that outlives the CLIs' cleanup) needs long retention. No blocking issue found. Optional: an owner-chosen retention setting, without nagging.

#### 12g – Pseudonymisation, local exposure and the salt after a Clear (F19, F28, NOTE)

**F19.** `projectHash` is HMAC-SHA256 with a salt kept in `snapshots/salt.json`, beside the rows (`ProjectHasher.cs`; ADR-0008 amendment of #562 "The salt"). Pseudonymised data that can be attributed with additional information is still personal data (Recital 26). Texts and docs must say "hashed" or "coded", never "anonymous". The files are readable by every process of the user, including AI CLIs that run as the user. Logs from `SnapshotStore.cs` at `a3c24ec` hold months, line numbers and exception types only; keep a rule that no log line pairs a project path with its hash.

**F28.** A Clear keeps the salt (ADR-0008 amendment of #544: "A Clear does not delete the salt"). Rows written after a Clear therefore share their `projectHash` with any copy made before it (an earlier export, a backup). Recommendation: the Clear confirmation says "deletes the stored history", not "start fresh", and neither the Clear confirmation nor the export note suggests that a Clear makes later data unlinkable to earlier copies.

#### 12h – "No network call" has no proving test yet (F20, SHOULD FIX)

**Design.** "#69 needs a test or check that the store and its writer make no network call" (`docs/metrics.md`; ADR-0021 decision 4). #549's test list has none. At `a3c24ec` the only HTTP client is the update check.

**Recommendation.** Add an architecture test, for example `UsageHistory_StoreWriterAndConsent_ReferenceNoNetworkTypes` (no reference to `System.Net.Http`, `System.Net.Sockets` or `IHttpClientFactory` from the snapshot, consent and writer namespaces), so the text claim "not sent anywhere" stays testable.

#### 12i – Employer, administrator and backup access on managed machines (F21, SHOULD FIX)

**Design.** `UserOnlyFolderAccess.cs` sets one inheritable rule, full control for the current user, and removes inherited rules. Clear and withdraw delete files under the data root (ADR-0008 amendments of #544 and #562).

**Assessment.** The likeliest misuse on a work machine needs no export. On a managed Windows device, administrators can take ownership of a folder whose ACL lists only the user, and backup or endpoint tools that run with backup privileges read it anyway. File History, OneDrive (for a configured root), restore points and enterprise backups keep copies that Clear and withdraw do not reach. This is the "act as an employer" misuse that ADR-0029 warns against, under the power imbalance described in EDPB 05/2020 paras. 21–22, and it may make the employer a controller (point 1; C-40/17 para. 68). The app cannot prevent it; it can avoid promising otherwise.

**Recommendation.** The user guide, and a short line in the text or its second layer: "On a computer that your employer manages, its administrators and backup tools can usually read these files. Clear and switching off delete them on this computer, not copies in backups." No text says "only you can read it".

#### 12j – Art. 9 through indirect revealing (F24, NOTE)

**Assessment.** Art. 9(1) covers personal data "revealing" special categories, such as religious beliefs or health. The CJEU holds that data which reveal a special category indirectly, after an intellectual operation of deduction or cross-referencing, fall under that strengthened protection (C-184/20, *OT*, paras. 123 and 127–128). Two routes exist here: free-form names (F13), and day-level activity patterns if an employer obtains them, since gaps can line up with sick leave or religious holidays. Likelihood is low and the data stays local; no severity change to F13. Recommendation: the `agent-names` text advice covers health, religion and similar terms (F13); the DPIA screening says "none intended" rather than "none stored" (point 11).

#### 12k – Art. 8, Art. 21 and Art. 18 (F25, F26, NOTE)

**F25.** Art. 8(1) applies where consent is the basis in relation to information society services offered directly to a child. A local, free, open-source tool whose maker provides no service to the user is hard to see as such an offer, and its users are developers. Considered; no action.

**F26.** Art. 21(1) gives a right to object to processing based on Art. 6(1)(e) or (f). With consent as the only basis for the usage history, it does not apply, so the user guide's list of rights should not offer "object". The paused states (no writes, data kept) work in practice like a restriction, but the docs should not call them "restriction under Art. 18", whose grounds (Art. 18(1)) are different. ADR-0021 item 8's legitimate-interest text is superseded for the metric contributions (amendment of 2026-12-19) and is not relied on here.

#### 12l – One withdrawal reaching another kind (F29, NOTE)

**Design.** The ADR-0021 amendment of 2026-12-19 ("Open points") and the ADR-0008 amendment of #544 leave open where the delete of one consent kind stops in the shared `snapshots/` month files, since ADR-0021 item 4 puts per-prompt records in those files and `prompt-records` is a separate consent.

**Assessment.** No effect on #555 as long as `prompt-records` stores nothing (#549: entries of other kinds are kept, never created). It must be settled before any other kind writes to `snapshots/`, or a withdrawal of `usage-history` (which deletes the whole folder, #549) would delete another kind's data, or the reverse. Recommendation: keep the open point visible in the ADR with that trigger.

### What holds up well

For balance, for these parts of the design no blocking issue was found: opt-in with default off and equal-weight choices; no consent wall (app fully usable); back-fill only after consent; names as a separate, dependent consent; an append-only answer list with immutable texts; deletion by withdrawal including salt, watermark, journal and aside copies, in a durable order; user-only ACLs that fail closed; no fallback to another basis after withdrawal; and ADR-0029's exclusion of evaluation, which keeps WP248 criterion 1 out.

---
