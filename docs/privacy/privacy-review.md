# Privacy review of the usage history feature (#555, first release of #69)

> **AI-assisted review, not a privacy officer or lawyer.**
>
> Performed by Claude (Anthropic), model Claude Opus 5.5, acting as an AI agent, on 2026-12-20, at repository commit `a3c24ec` of `qvotaxon/ai-session-stats`.
> This is **not legal advice** and not a review by a data protection officer, privacy officer or lawyer. It does not say that the lawful basis is sufficient or that the app is GDPR-compliant.
> **Version 2** incorporates the findings of an independent second AI review, done by another Claude Opus 5.5 agent in a clean context ([`second-review.md`](second-review.md)). Both reviews were done by AI.

## 1. Revision history

- **v1 (2026-12-20):** first AI-assisted review of the design, at commit `a3c24ec`.
- **v2 (2026-12-20):** revised after the independent AI second review ([`second-review.md`](second-review.md)). Changes:
  - F2: says that the blocker is the texts (F1), not the gate text; weighs the last sentence of Recital 18; no gendered pronoun for the author.
  - F3: reframed. People give consent, not accounts; the gap is that the app cannot establish whose sessions the folders hold. Adds the access side effect, the flag definition and an unticked, unbundled confirmation.
  - F4, F7, F11, F13, F15: changed as the second review proposed (passive employer access, names after an explicit "no", WP260 pinpoint corrected to paras. 35–36, back-fill wording, Art. 9 angle, both limbs of ePrivacy Art. 5(3)). The quote from Telecommunicatiewet art. 11.7a is replaced by a paraphrase, marked as not verified word for word.
  - F14 split: part (c), on day-level rows in the export, moved from SHOULD FIX to NOTE (F14c).
  - New findings F21–F29: employer, administrator and backup access; names kept after an explicit "no"; compliance wording in the README and user guide; Art. 9 through names (C-184/20); Art. 8; Art. 21 and 18; plain language; the salt surviving a Clear; one withdrawal reaching another consent kind.
  - Three sentences reworded so that nothing implies sufficiency or compliance. Summary, counts, GDPR checklist, text checklist and sources updated. Local file paths replaced by repository paths.

---

## 2. Scope and method

### What was examined

- The design of the usage history feature, against every point named by the compliance gate of the ADR-0021 amendment of 2026-12-19 ("Compliance gate: an AI-assisted privacy review") and by the gate criterion of issue #555, plus further points (points 1 to 12 below).
- Documents read in full: `docs/adr/0021-store-developer-insights-in-sqlite-next-to-the-metric-jsonl-files.md` (with the amendments of 2026-12-19, #543, and 2026-12-20, #562), `docs/adr/0008-usage-snapshot-store.md` (with all its amendments: #248, #544, #562, #580), `docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md`, `docs/adr/0029-session-insights-helps-the-developer-and-never-evaluates-them.md`, `docs/metrics.md` (sections "Usage metrics over time" and the consent rules in "Developer insights"), issues #549, #555, #579 and #580, and the privacy parts of `README.md`, `docs/user-guide.md` and `docs/api-contract.md`.
- Code at commit `a3c24ec`, read only: `apps/backend/src/Application/Common/SessionInsightsOptions.cs` (data root, source roots, service-account options), `apps/backend/src/Application/Snapshots/IConsentGate.cs` (`NoConsentGate`), `apps/backend/src/Application/Snapshots/ProjectHasher.cs`, `apps/backend/src/Application/Snapshots/ContributionRecord.cs`, `apps/backend/src/Infrastructure/Snapshots/SnapshotStore.cs` and `UserOnlyFolderAccess.cs`, `apps/backend/src/Infrastructure/DependencyInjection.cs`, a search for HTTP clients in `apps/backend/src`, and the test names in `apps/backend/tests/Infrastructure.Tests/Snapshots/`.
- Legal sources: the GDPR on EUR-Lex, EDPB Guidelines 05/2020 (consent), 07/2020 (controller and processor), 2/2023 (Art. 5(3) ePrivacy), the Article 29 Working Party guidelines WP260 rev.01 (transparency) and WP248 rev.01 (DPIA), the CJEU judgments C-210/16, C-25/17, C-40/17 and C-184/20, the ePrivacy Directive, the Dutch Telecommunicatiewet and the Dutch Autoriteit Persoonsgegevens (AP) DPIA list as published in the Staatscourant. Every source is listed with its URL in section 8.

### What was not examined

- **The consent texts.** Version 1 of the `usage-history` and `agent-names` texts does not exist yet; issue #549 writes them. **The review of the texts is pending and must be repeated on the real wording before #555 merges** (F1). Section 6 gives the checklist for that later review.
- Implementation that does not exist yet: the consent store (#549), the writer (#551), the Clear and back-fill (#552), the prompt and the Settings card (#555). Tests named from issues are requirements, not evidence, unless marked "exists" (at `a3c24ec`).
- The other consent kinds (`prompt-records`, `effort-ratings`, `build-test-outcomes`). The ADR-0021 gate says each later kind's text gets the same AI-assisted examination before its consent screen ships; **this review does not cover them**, and the #555 pull request body should say so. Their one effect on this release is recorded as F29.
- The SQLite store of #252, reports and Evolve, except where they touch the usage history.
- A specific user's, employer's or customer's situation, works council agreements, and national employment law beyond the AP list.

### Method

Each point states what the design says (with document and section), an assessment against the sources, a severity and a recommendation. Severity:

- **BLOCKING**: should block the merge of the #555 pull request.
- **SHOULD FIX**: fix before release, but not a hard block.
- **NOTE**: worth knowing or recording; no change required for the release.

Wording rule: "no blocking issue found on this point", "gap", "risk", "open". Nothing here says that the basis is sufficient, that a measure is appropriate in the sense of Art. 32, or that the app is compliant.

---

## 3. Summary

### Blocking findings

1. **F1 – The consent texts are not reviewed.** They do not exist yet. The gate (ADR-0021 amendment of 2026-12-19, "Compliance gate"; #555 "Gate (privacy review)") requires that the AI-assisted review covers the texts that this release asks for. This review covers the design only. A text review on the final wording of `usage-history` v1 and `agent-names` v1, in every variant, must be done and recorded before #555 merges. Section 6 is its checklist.
2. **F2 – No controller position is recorded, and the texts cannot be finished without one.** ADR-0021 keeps "Who the controller is. > TODO: confirm". The gate text itself does not forbid merging with that TODO open; the point blocks because the texts of F1 must say who, if anyone, is responsible, and that follows from a position. Proposed position (point 1): the app author receives no data and on the sources read is most likely not a controller of the usage history; private use most likely falls under the household exemption; at work the user, or an employer or customer that directs the use, may be the controller. The owner records a position in an ADR-0021 amendment, labelled as resting on this AI-assisted review.
3. **F3 – The app cannot establish whose sessions its source folders hold.** When the process user is not the owner of the source folders, or a source or config folder is configured, the person who clicks "Keep" may not be the person whose sessions are read (a shared or terminal-server folder, another person's profile). The design only shows a warning on the Settings card and keeps writing. The text claim "your own sessions only" (#549) would be unverified exactly there, and ADR-0017 is a hard rule. Fix: an unticked confirmation in the prompt, `give` refused without it, and a pause when a flag appears later (point 10).

### All findings

| ID | Point | Finding | Severity |
|---|---|---|---|
| F1 | 9, 6 | Consent texts v1 not written; text review pending and must be repeated before merge | **BLOCKING** |
| F2 | 1 | Controller position not recorded; texts, README and user guide depend on it | **BLOCKING** |
| F3 | 10 | The app cannot establish whose sessions the folders hold (other process user, configured source or config folder); only a card warning | **BLOCKING** |
| F4 | 2 | Employment context: consent rarely free if the employer requires the use; docs and text silent | SHOULD FIX |
| F5 | 3 | Consent record: `textVersion` does not identify the exact text shown (folder variant, surface, language) | SHOULD FIX |
| F6 | 4 | `new-text-declined`: data kept and trends shown after a "no" to the new text; no rule for a text change that fixes a defective earlier text | SHOULD FIX |
| F7 | 5 | Lost record plus decline: data kept indefinitely with no consent record; the re-ask prompt offers no delete | SHOULD FIX |
| F8 | 6 | Renamed-aside consent files kept until a withdrawal of `usage-history` | NOTE |
| F9 | 7 | Configured data root: uninstall leaves `consents.json`, aside files and (on the design's wording) the usage history; README says uninstall deletes everything | SHOULD FIX |
| F10 | 8 | `session-total` rows covered by `usage-history`; text must name cost and premium-request figures | NOTE |
| F11 | 9 | Art. 13 / transparency items missing or inaccurate in the planned texts and current docs | SHOULD FIX |
| F12 | 12a | Synchronised data root: "not sent anywhere" becomes untrue through the sync client; warning on the card only | SHOULD FIX |
| F13 | 12b | `agent-names` without allowlist: custom names may hold customer, colleague or sensitive terms | SHOULD FIX |
| F14 | 12c | Export: consent record not named as part of it; salt inclusion not stated | SHOULD FIX |
| F14c | 12c | Export shows on which days AI was used; a note in the export dialog is advisable | NOTE |
| F15 | 12d | ePrivacy Art. 5(3) (both limbs) and Telecommunicatiewet art. 11.7a: on the sources read, not applicable to local reading and storing | NOTE |
| F16 | 11 | DPIA screening: not indicated for voluntary individual use; likely required for an employer that uses the app to monitor | NOTE |
| F17 | 12e | Withdrawal is a switch plus one confirmation, giving is one click | NOTE |
| F18 | 12f | Metric rows kept until cleared, no time limit | NOTE |
| F19 | 12g | `projectHash` is pseudonymous, not anonymous; files readable by every process of the user | NOTE |
| F20 | 12h | "No network call by the store and writer" has no proving test yet | SHOULD FIX |
| F21 | 12i | Employer, administrator and backup access on managed machines, with no export needed; Clear and withdraw do not reach backups | SHOULD FIX |
| F22 | 5 | Names kept after an explicit "no" to `agent-names` in a lost-record re-ask (and, more weakly, after `new-text-declined` of `agent-names`) | SHOULD FIX |
| F23 | 9 | Compliance wording in the README and user-guide changes of #555 can read as a statement of compliance | SHOULD FIX |
| F24 | 12j | Art. 9 through indirect revealing (free-form names, day patterns), C-184/20 | NOTE |
| F25 | 12k | Art. 8 (child's consent): considered, not applicable on the reading here | NOTE |
| F26 | 12k | Art. 21 (objection) not applicable to consent-based processing; paused states are not "restriction under Art. 18" | NOTE |
| F27 | 9 | Plain language: internal terms ("salt", "project key", "watermark") must not reach the interface | NOTE |
| F28 | 12g | A Clear keeps the salt, so rows after a Clear can be linked to copies made before it | NOTE |
| F29 | 12l | ADR-0021 open point "one withdrawal reaching another kind" is not settled | NOTE |

Counts: **BLOCKING 3, SHOULD FIX 13, NOTE 14** (30 findings).

---

## 4. Findings per point

The findings F1 to F29, each with what the design says, the assessment with sources, the severity and a recommendation, are in [`privacy-review-findings.md`](privacy-review-findings.md). That file is part of this review (version 2) and carries the same banner. The summary table in section 3 lists them all.

## 5. GDPR checklist for the PR body of #555

Proving tests are named from #549, #555 and #579, from the code at `a3c24ec` (marked "exists"), or proposed here (marked "add"). A named gap is a finding of this review.

| Requirement | Proving test, or named gap |
|---|---|
| Art. 6(1)(a) – no storage without consent | proving test: `Store_WithoutConsent_CreatesNoFileOrFolder`, `Upsert_ConsentOffWhileFolderExists_WritesAndCreatesNothing` (exist); `Startup_FreshInstall_NoRecord_NotAskedPromptOpens`, `ConsentState_EachRuleInOrder` (#549). Named gap: F3 – the app cannot establish whose sessions the folders hold |
| Art. 6(1)(a) – names only with `agent-names` | proving test: `Upsert_NamesWithoutAgentNamesConsent_NoNameFile` (exists); `ConsentStore_NamesWithoutHistory_Refused` (#549); `409 consent-required` test (#555). Named gap: F22 – names kept after an explicit "no" (add `Reask_AfterLostRecord_NamesStored_NamesQuestionOffersDelete`) |
| Art. 4(11), Recital 32 – unambiguous, no preselection | proving test: Vitest "equal weight and no selection", "declining sends no grant", "closing records the decline once" (#555); `ConsentState_ClosingSendsDecline_AsksOnce` (#549); add `ConsentPrompt_FlagRaised_ShowsWarningAndUntickedConfirmation` (F3) |
| Art. 7(1) – demonstrate consent | proving test: `ConsentStore_WithdrawThenRegrant_KeepsAllAnswers`, `ConsentStore_EveryTextVersion_ResolvesToText`, `ConsentStore_DerivedGivenAtWithdrawnAtTextVersion` (#549). Named gap: F5 – text variant and surface not recorded (add `ConsentStore_AnswerRecordsTextVariantAndSurface`); F7 – data kept without a record |
| Art. 7(2) – request clearly distinguishable | proving test: Vitest "consent before 'what is new'" (#555). Named gap: F1 – texts not written or reviewed |
| Art. 7(3) – withdraw at any time, as easy as giving, informed before giving | proving test: Vitest "switch off sends `withdraw` after confirmation" (#555); `ConsentPut_WithdrawInPausedState_DeletesEverything` (#555); `ConsentStore_NamesWithdrawWhileHistoryNotGiven_Allowed` (#549). Named gap: F1 – the text must state the right to withdraw; F6 – withdraw offered in place at a declined new text |
| Art. 7(4) – not conditional | add `App_UsageHistoryDeclined_AllPagesWork` |
| Art. 8 – child's consent | not applicable on the reading here (F25) |
| Art. 9 – special categories | no blocking gap; F24 – text advice on sensitive terms in names (F13) |
| Art. 12 – clear and plain language | Named gap: F1 (text review pending); F11; F27 – no internal terms in the interface |
| Art. 13 – information | Named gap: F11 (responsibility statement, legal basis, retention criterion, back-fill, rights, pseudonymous hash, plain-text files, synchronised and configured folders); F2 (controller position); F21 (administrator and backup access) |
| Art. 5(1)(a) – transparency of the docs | Named gap: F23 – no compliance wording in the README and user-guide changes; F9 – README uninstall statement |
| Art. 5(1)(b) – purpose limitation | proving test: none specific; ADR-0029 enforcement and the purpose sentence of the text. Named gap: F1 – the text must state the purpose and that it never evaluates the user |
| Art. 5(1)(c) – minimisation | proving test: record schema (`ContributionRecord.cs` holds no name, path or file name; exists); `Withdraw_Names_RemovesJournalNameParts` (#549). Named gap: F13 – names without allowlist |
| Art. 5(1)(d) – accuracy, nothing counted twice | proving test: `Contributions_SumEqualsSessionTotals`, `Contributions_DenialRowInTwoFiles_CountedOnceOnFirstFile` (#579); the #580 amendment rules |
| Art. 5(1)(e) – storage limitation | proving test: `Withdraw_History_DeletesAsideConsentFiles`, `Startup_WithdrawalRecordedDataPresent_Finished` (#549). Named gap: F7, F22 – holding after a lost-record decline; F9 – configured root after uninstall |
| Art. 15 – access | proving test: Vitest "export calls the picker before the fetch and shows the copy note" (#555). Named gap: F14 – consent record not named in the export (add `Export_IncludesConsentAnswers`); F3 – data subject's own access to the files in a service-account setup |
| Art. 17 – erasure | proving test: `ConsentPut_WithdrawInPausedState_DeletesEverything` (#555), `Withdraw_AnswerDurableBeforeAnyDelete`, `Startup_HistoryWithdrawn_FolderLockMarkersAndAsideFilesRemoved` (#549), `Clear_KeepsSaltAndClearedJson_CreatesNoSalt`, `DeleteHistory_WhileLockHeldByStore_FolderAndLockRemoved` (exist). Named gap: F9 – configured root at uninstall; F21 – backups not reached (docs); F28 – the salt survives a Clear (docs) |
| Art. 18, Art. 21 | not applicable as rights tools here (F26); docs must not offer "object" |
| Art. 20 – portability | proving test: export as plain JSON (#555). Named gap: F14 – salt exclusion not stated (add `Export_ExcludesSalt`) |
| Art. 25 – by design and by default | proving test: `NoConsentGate` default registration (`DependencyInjection.cs`, exists); `Grant_First_NoAnswersNoFiles_SaltCreated`, `Startup_Paused_DataKept` (#549) |
| Art. 32 – security | proving test: `MonthFile_AfterRewrite_StillUserOnly`, `Acl_CannotBeSet_NothingWrittenAndStateReported` (exist); `ConsentsJson_AfterSecondWrite_StillUserOnly`, `FolderFlag_SynchronisedFolder_Raised` (#549). Named gap: F12 – synchronised-folder variant in the prompt; F20 – no-network test (add `UsageHistory_StoreWriterAndConsent_ReferenceNoNetworkTypes`) |
| Art. 35 – DPIA | no named gap for the app on this screening (F16); record the screening in the ADR; user-guide note for employers |
| ePrivacy Art. 5(3) / Tw art. 11.7a | not applicable on the sources read, storage limb open, consent obtained in any case (F15); proving test: the no-network test of F20 |
| ADR-0017 – own sessions only | proving test: `FolderFlag_ProcessUserDiffersFromSourceOwner_Raised`, `FolderFlag_SourceRootOrConfigDirConfigured_Raised` (#549), Vitest "the folder warnings" (#555). Named gap: F3 – flag definition, confirmation in the prompt, writing not stopped (add `ConsentPut_GiveWhileProcessUserDiffers_WithoutConfirmation_409`, `Writer_FlagRaisedAfterGrant_PausesUntilConfirmed`) |
| ADR-0029 – help, never evaluate | proving test: held-sessions line without colour, icon or button (#555 Vitest). Named gap: none; F14c and F21 are docs points |
| Scope | the PR body states that later consent kinds are not covered by this review (ADR-0021 gate); F29 stays open |

The PR body must also state, visibly: "AI-assisted review, not a privacy officer or lawyer", and must not claim that the basis is sufficient (ADR-0021 amendment, "Compliance gate").

---

## 6. Checklist for the later review of the consent texts

Run this on the final wording of `usage-history` v1 and `agent-names` v1, in every variant (default folder, configured folder, synchronised folder, flag with confirmation). Sources: Art. 4(11), 7, 12, 13; EDPB 05/2020 paras. 42, 60, 64, 90, 113–114; WP260 paras. 13, 29–31, 35–36; ADR-0021 decisions 4, 9, 11; `docs/metrics.md`.

**Must contain (both texts unless marked):**

- [ ] What is kept, in concrete words: token counts by type, model names, tool calls and failures, hook runs and failures, permission refusals, turn counts, counts of subagents and skills, cost figures (estimated dollars, Copilot premium requests), per session and per day, with a coded (hashed) project id and the CLI's session id. (`agent-names`: the names of agents, skills, subagents and plugins, stored exactly as written, including your own custom ones.)
- [ ] What is never kept: prompts, answers, file contents, file or folder paths, project names.
- [ ] From whose data: only your own Claude Code and Copilot CLI sessions on this computer.
- [ ] Where: on this computer, in your own user folder, or "in the folder you configured"; in the synchronised variant, that the sync client copies it to its cloud.
- [ ] That sessions already on the computer are included (back-fill): "as far back as Claude Code still keeps them (30 days unless you changed it)"; no depth promised for Copilot.
- [ ] What it is used for: showing you your own usage over weeks and months, which pages show it; and that it never scores or evaluates you.
- [ ] Consequence of granting; consequence of not granting (no history and no trend figures; the rest of the app works). The word is "consequence".
- [ ] Session Insights sends it nowhere and shares it with nobody; its makers do not receive it.
- [ ] How long: until you clear it or switch it off; no automatic deletion.
- [ ] That you can switch it off at any time, and that switching off deletes it in one action (Art. 7(3), Art. 13(2)(c)).
- [ ] (`usage-history`) Switching it off also switches off the names consent and deletes the names.
- [ ] (`agent-names`) It can be given only while usage history is on; advice against names that hold personal or customer names, or health, religious or similar terms.
- [ ] That you can see and save a copy (export) in Settings.
- [ ] That the files are plain readable text on your computer; in the text or its second layer, that on a managed computer administrators and backup tools can usually read them, and that backups are not deleted by Clear or switch-off.
- [ ] A visible version marker (for the record of F5).
- [ ] For work use: that this is your own choice, with a pointer to the user-guide section on employer use (F4).
- [ ] In the flag variant: the unticked confirmation that the folders hold only your own sessions (F3), worded as a factual statement.
- [ ] In a lost-record re-ask where names are stored: that names are already stored, with "Delete the stored names" as an equal choice (F22).

**Must avoid:**

- [ ] Any claim that the app never connects (the update check exists).
- [ ] Any claim that the files are encrypted, "secure", or that "only you can read" them.
- [ ] "Anonymous" or "anonymised" for the project id (it is pseudonymous).
- [ ] Internal terms: "salt", "project key" (unexplained), "watermark", "text version", "consent kind", "held sessions" (F27).
- [ ] Vague words: "may", "might", "some", "often", "possible" (the qualifiers WP260 para. 13 names), and also "for example" where a full list is possible.
- [ ] "Risk" for the consequence of declining; any wording that pressures (no "recommended", no badge, no colour on Keep).
- [ ] Bundling with "what is new", terms, or other questions (Art. 7(2)); the F3 confirmation must not be bundled with "Keep".
- [ ] Naming a controller with contact details unless the owner decides so in F2.
- [ ] Any value word about the user (ADR-0029 item 6).
- [ ] Claims that are untrue in a variant (for example "your own user folder" when the folder is configured, "not sent anywhere" without the sync caveat in a synchronised folder).
- [ ] "Start fresh" for a Clear (F28); "object" or "restriction" as rights (F26); "compliant" or "lawful" (F23).

**Interface checks around the text:** equal-weight buttons, nothing preselected; names asked only after Keep; closing sends decline and does not reopen; withdraw in the same Settings card, one confirmation step; each claim maps to a test (`ConsentTexts_EachHasCoverageUseAndBothConsequences`, `ConsentTexts_History_SaysNamesWithdrawnAndDeleted`, `ConsentTexts_NoEncryptionOrNeverConnectsClaim`, `ConsentTexts_ConfiguredDataRoot_UsesConfiguredFolderForm` from #549; `ConsentTexts_SynchronisedDataRoot_UsesSynchronisedForm` to add).

---

## 7. Limitations of this review

- **It is an AI review**, revised after an AI second review. Both are Claude models; a clean context lowers but does not remove shared blind spots. Neither has professional standing. This is not legal advice and not a review by a data protection officer, privacy officer or lawyer.
- **Sources were read through a fetch tool** that returns a model-made rendering of each page, not always its raw text, and sometimes a stored copy from an earlier date. Article numbers, paragraph numbers and short quotes are as returned. The English PDF of WP260 could not be fetched; the German-language version hosted by the Thuringian data protection authority was used. The AP's own web pages could not be fetched; the AP DPIA list was read in the Staatscourant. The exact wording of Telecommunicatiewet art. 11.7a(1) could not be verified; it is paraphrased. The phrase of Recital 18 on "no connection to a professional or commercial activity", EDPB 07/2020 para. 68's addition on a provider with no purpose of its own, and the "DPIA required" column of the WP248 employee-monitoring example were not echoed back word for word. Paragraph references should be spot-checked against the originals.
- **No access to the real consent texts**, which do not exist yet (F1).
- **No knowledge of a specific user's, employer's or customer's situation**, contracts, works council agreements or internal policies, which can change who the controller is and what is allowed.
- **Law as of the sources fetched on 2026-12-20.** No national case law, AP enforcement decisions or literature beyond the listed sources was examined. Whether a person processing only their own data outside a household context has GDPR duties towards themselves was not settled by any source read.
- **Implementation not yet written** for most of the design; tests named from issues are requirements, not evidence.

---

## 8. Sources

Legal and regulatory sources (fetched on 2026-12-20; some came back as stored copies of earlier dates):

1. Regulation (EU) 2016/679 (GDPR), EUR-Lex: https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:32016R0679 — Art. 2(2)(c), 4(1), 4(7), 4(11), 5, 6(1)(a), 7, 8(1), 9(1), 12(1), 13, 15(3), 17(1)(b), 18(1), 20(1), 21(1), 24(1), 25, 26(1), 32, 35, 88; Recitals 18, 26, 32, 39, 42, 43, 78.
2. EDPB, Guidelines 05/2020 on consent under Regulation 2016/679, version 1.1 (adopted 4 May 2020): https://www.edpb.europa.eu/system/files/documents/files/file1/edpb_guidelines_202005_consent_en.pdf (landing page: https://edpb.europa.eu/our-work-tools/our-documents/guidelines/guidelines-052020-consent-under-regulation-2016679_en)
3. EDPB, Guidelines 07/2020 on the concepts of controller and processor in the GDPR, version 2.1 (adopted 7 July 2021): https://www.edpb.europa.eu/system/files/documents/2023-10/EDPB_guidelines_202007_controllerprocessor_final_en.pdf (landing page: https://www.edpb.europa.eu/documents/guideline/guidelines-072020-on-the-concepts-of-controller-and-processor-in-the-gdpr_en)
4. Article 29 Working Party, Guidelines on transparency under Regulation 2016/679, WP260 rev.01 (adopted 29 November 2017, revised 11 April 2018). German-language version hosted by the Thüringer Landesbeauftragter für den Datenschutz: https://tlfdi.de/fileadmin/tlfdi/themen/20180411_wp260_rev01.pdf ; document record on the European Commission site: https://ec.europa.eu/newsroom/article29/items/622227 ; English EDPB PDF (could not be fetched): https://www.edpb.europa.eu/system/files/2023-09/wp260rev01_en.pdf
5. Article 29 Working Party, Guidelines on Data Protection Impact Assessment, WP248 rev.01 (adopted 4 April 2017, revised 4 October 2017), copy hosted by the Romanian data protection authority: https://dataprotection.ro/servlet/ViewDocument?id=1434
6. CJEU, C-40/17, *Fashion ID*, judgment of 29 July 2019: https://eur-lex.europa.eu/legal-content/EN/TXT/?uri=CELEX:62017CJ0040
7. CJEU, C-210/16, *Wirtschaftsakademie Schleswig-Holstein*, judgment of 5 June 2018: https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:62016CJ0210
8. CJEU, C-25/17, *Jehovan todistajat*, judgment of 10 July 2018: https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:62017CJ0025
9. CJEU, C-184/20, *OT v Vyriausioji tarnybinės etikos komisija*, judgment of 1 August 2022: https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:62020CJ0184 — paras. 123, 127–128.
10. Autoriteit Persoonsgegevens, Besluit inzake lijst van verwerkingen van persoonsgegevens waarvoor een gegevensbeschermingseffectbeoordeling (DPIA) verplicht is, Staatscourant 2019, nr. 64418 (27 November 2019): https://zoek.officielebekendmakingen.nl/stcrt-2019-64418.pdf (also on the AP site: https://www.autoriteitpersoonsgegevens.nl/uploads/imported/stcrt-2019-64418.pdf ; the AP's DPIA web pages could not be fetched)
11. Directive 2002/58/EC (ePrivacy Directive), consolidated version of 19 December 2009, EUR-Lex: https://eur-lex.europa.eu/legal-content/EN/TXT/HTML/?uri=CELEX:02002L0058-20091219 — Art. 3, 5(3).
12. EDPB, Guidelines 2/2023 on Technical Scope of Art. 5(3) of ePrivacy Directive, version 2.0 (adopted 7 October 2024): https://edpb.europa.eu/system/files/2024-10/edpb_guidelines_202302_technical_scope_art_53_eprivacydirective_v2_en_0.pdf — paras. 36, 39, 44, 53.
13. Telecommunicatiewet, art. 11.7a, wetten.overheid.nl (version in force from 15 August 2026; paraphrased, exact wording not verified): https://wetten.overheid.nl/jci1.3:c:BWBR0009950&hoofdstuk=11&paragraaf=11.1&artikel=11.7a

Second review:

14. Independent AI second review of v1 of this document: [`second-review.md`](second-review.md).

Repository documents and code (commit `a3c24ec`, read only):

- `docs/adr/0021-store-developer-insights-in-sqlite-next-to-the-metric-jsonl-files.md` (with the amendments of 2026-12-19, #543, and 2026-12-20, #562)
- `docs/adr/0008-usage-snapshot-store.md` (with the amendments #248, #544, #562, #580)
- `docs/adr/0017-gdpr-compliance-and-own-sessions-only-are-ground-rules.md`
- `docs/adr/0029-session-insights-helps-the-developer-and-never-evaluates-them.md`
- `docs/metrics.md`, `README.md`, `docs/user-guide.md`, `docs/api-contract.md`
- Issues #549, #555, #579, #580
- Code: `apps/backend/src/Application/Common/SessionInsightsOptions.cs`, `apps/backend/src/Application/Snapshots/IConsentGate.cs`, `ProjectHasher.cs`, `ContributionRecord.cs`, `apps/backend/src/Infrastructure/Snapshots/SnapshotStore.cs`, `UserOnlyFolderAccess.cs`, `apps/backend/src/Infrastructure/DependencyInjection.cs`, `apps/backend/src/Infrastructure/Updates/AppUpdates.cs`, `apps/backend/tests/Infrastructure.Tests/Snapshots/SnapshotStoreTests.cs`, `SnapshotStoreDiskTests.cs`
