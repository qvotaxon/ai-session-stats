# Second review of the consent text review (`usage-history` v1 and `agent-names` v1)

> **AI-assisted second review, not a privacy officer or lawyer.**
> Written by an AI agent: Claude Opus 5.6 (model ID `claude-opus-5-6`), on 2026-12-21, in a clean context. It is not legal advice and has no professional standing. It does not decide whether consent is a sufficient basis, and it makes no statement that the app meets the GDPR or any law.

## 1. Provenance and overall verdict

| Item | Value |
|---|---|
| Reviewer | AI agent, Claude Opus 5.6 (`claude-opus-5-6`), other than the first reviewer (Claude Sonnet 5.6) |
| Date | 2026-12-21 |
| Document reviewed | [`consent-text-review.md`](consent-text-review.md), document version 1, at commit `28c3d49` |
| Texts and code | `ConsentTexts.cs` and related code; unchanged between `fa74dc1` and `28c3d49` |

**Overall.** The first review is sound. Every finding points at something that is really in, or missing from, the texts, and the four BLOCKING findings are rightly blocking. No finding is rejected. The corrections are:

- two severity changes: T6, and the first half of T10, belong with the blocking findings;
- one wrong citation: WP260 para. 13 on "can" (T18);
- three recommended sentences that would themselves not be fully true (T3, T12, T14);
- one side effect that is not mentioned: the second option of T1 leads to a new consent question later.

Section 4 lists the points the first review missed. Section 7 gives the wording to tighten.

| Verdict | Count | Findings |
|---|---|---|
| AGREE | 6 | T4, T5, T9, T19, T20, T21 |
| AGREE WITH CHANGES | 15 | T1, T2, T3, T6, T7, T8, T10, T11, T12, T13, T14, T15, T16, T17, T18 |
| DISAGREE | 0 | None as a whole. One sub-claim of T18 is rejected. |

## 2. Verdict per finding

"Severity" is the first review's severity, with this review's opinion.

| # | Verdict | Severity | Reason in short |
|---|---|---|---|
| T1 trend pages | AGREE WITH CHANGES | BLOCKING, right | True: no trend page at this commit, and #555 puts #550, #70 and #72 out of scope. The consequence of the second option is missing (3.1). |
| T2 flag confirmation | AGREE WITH CHANGES | BLOCKING, right | The code has no text, refusal or pause. #555 already carries the requirement in a comment, and a fifth enum value is the wrong shape (3.2). |
| T3 back-fill | AGREE WITH CHANGES | BLOCKING, right | The gap is real. The proposed "30 days" clause is not true for every session (3.3). |
| T4 makers, work use | AGREE | BLOCKING, right | The ADR-0021 amendment of #596 says what the texts say on both points; no variant says either. The user guide has no section on use at work. |
| T5 undetected sync, network share | AGREE | SHOULD FIX, right | `IsSynchronised` checks three OneDrive variables and four folder names, and nothing checks for a network path. See also M7. |
| T6 online storage | AGREE WITH CHANGES | **Raise: treat as part of T4 (BLOCKING)** | Same kind of gap as T4: an owner-decided statement that is missing (3.4). |
| T7 "delete everything" | AGREE WITH CHANGES | SHOULD FIX, right | Right for `usage-history`. The `agent-names` text says "delete the names", so the point about `consents.json` does not apply there (3.5). |
| T8 withdrawal | AGREE WITH CHANGES | SHOULD FIX, right | The gap is slightly larger than stated (3.6). |
| T9 names depend on history | AGREE | SHOULD FIX, right | In section 6 of `privacy-review.md`; `GiveAsync` returns `NamesNeedHistory`; the text is silent. |
| T10 never-kept, subagents | AGREE WITH CHANGES | **Split: never-kept part BLOCKING, subagents SHOULD FIX** | ADR-0021 decision 4 asks for the never-kept statement in each text (3.4). |
| T11 re-ask form | AGREE WITH CHANGES | SHOULD FIX, right | Right. It should cite decision 5, and there are two more defects in when the form is shown (3.7, M3). |
| T12 retention | AGREE WITH CHANGES | SHOULD FIX, right | The gap is real. "Nothing is deleted automatically" is too absolute (3.8). |
| T13 export, readable files | AGREE WITH CHANGES | SHOULD FIX, right | Put most of it in a second layer (3.9). |
| T14 purpose, never evaluates | AGREE WITH CHANGES | SHOULD FIX, right | The proposed sentence promises more than the app controls (3.10). |
| T15 version marker | AGREE WITH CHANGES | SHOULD FIX, right | The record gap is larger: the re-ask form is not identified by any planned field (M4). |
| T16 list of what is kept | AGREE WITH CHANGES | SHOULD FIX, right | Checked field by field against `ContributionRecord.cs`. The proposed wording leaves out one cost unit (3.11). |
| T17 no-network test | AGREE WITH CHANGES | SHOULD FIX, acceptable | The test does not exist. #555 already lists it as an owner decision (3.12). |
| T18 plain language | AGREE WITH CHANGES | NOTE, right | The WP260 claim about "can" is a translation artefact and should be removed (3.13). |
| T19 names advice unlabelled | AGREE | NOTE, right | It is the `Extra` part, which `Full` prints without a label. |
| T20 false positive of sync detection | AGREE | NOTE, right | A segment named `Box` raises the flag (`FolderFlag_SynchronisedFolder_Raised`). It is also a claim that is untrue in a variant (section 5). |
| T21 comment and decisions differ | AGREE | NOTE, right | Confirmed. An owner decision in #615 gives each kind its own version number. |

## 3. Details for findings that are not a plain AGREE

### 3.1 T1 – trend pages (stays BLOCKING)

The facts hold. No file under `apps/frontend/src` contains the word "trend", and `docs/metrics.md` says "No screen shows them yet". #550, #70 and #72 are open.

What is missing is the effect of the second option, wording the texts for this release and naming the trend pages later. Criterion M1 of the ADR-0021 amendment of #611 makes "a new page or feature that depends on the kind" a **material** change. Naming the pages later then means a new text version, a new question to every user, a pause in writing until it is answered, and a new AI-assisted text review. The owner should see that when choosing. A third option is a purpose sentence that is true now and later, for example: "To keep figures about your own usage, so that Session Insights can show you how it changes over time. This version keeps them and lets you save a copy; it does not show them on a page yet." Whether adding the pages later would still be material under M1 is for the owner.

### 3.2 T2 – flag confirmation (stays BLOCKING)

Confirmed in the code: `VariantFor` reads only the two data-root flags, and `GiveAsync` reads no flag. Three corrections:

1. "#555's acceptance list names the warnings on the card, not this confirmation" is true of the issue body only. An owner-decision comment on #555 of 2026-12-20 records the prompt warning, the unticked confirmation, the `409` and two tests: `ConsentPut_GiveWhileProcessUserDiffers_WithoutConfirmation_409` and `ConsentPrompt_FlagRaised_ShowsWarningAndUntickedConfirmation`. The gap is the missing wording and code, not a missing requirement.
2. "No warning or confirmation wording exists" should read "none exists in the code". The sentence that the review quotes as an example is the draft from finding F3 in `privacy-review-findings.md`.
3. A fifth value of `ConsentTextVariant` would not work (M5).

### 3.3 T3 – back-fill (stays BLOCKING)

No text says that existing sessions are read. EDPB 05/2020 paras. 62 and 64(iii) support the point. WP260 para. 36 supports it too: the first layer should cover processing "which could surprise them".

The proposed clause "as far back as it still keeps them (30 days unless you changed it)" comes from section 6 of `privacy-review.md`. The Claude Code settings reference, fetched for this review, gives `30` as the default of `cleanupPeriodDays`. It also says that sessions started or last continued in Claude Desktop or Cowork are by default kept **past** that period, even when the user set the key. The number can therefore understate how far back the app reads. Suggested: "Sessions already on this computer are included, as far back as Claude Code and Copilot CLI still keep them." It gives no number, makes no promise and stays true if the default changes.

Edge case: in a re-ask after a lost record that follows a Clear, usage from before the Clear is not read back (ADR-0021, amendment of #543, decision 7). The re-ask form should not say that all existing sessions are included.

### 3.4 T6 and T10 – severity

The first review calls T4 blocking because the owner decided what the texts say and the texts do not say it. The same holds for two more statements:

- "there is no online storage for it" (T6);
- "never prompts, answers, file contents or paths" in **each** text (T10, first half).

Both are in decision 4 of the amendment of #543, "as far as it is true for its kind". An acceptance criterion of #555 says the consent texts meet decisions 4, 9 and 11, so #555 cannot tick that criterion without them. By the first review's own definition ("should be fixed or decided before #555 merges") they block. The practical weight of T6 is small, because "not sent anywhere and not shared" covers most of it. Merging T6 into T4, as one edit to one sentence, is enough.

The second half of T10 stays SHOULD FIX. It could mention that, by the ADR-0008 amendment of #562, no source writes kind `agent` today: every "agent" name stored now is a subagent name.

### 3.5 T7 – what switching off deletes

The code confirms it: `WithdrawAsync` deletes the history folder and the renamed-aside files and keeps `consents.json`. The heading says "(all …)", but "everything it stored" is only in `usage-history`. For `agent-names` only the part about exports, backups and sync copies applies.

### 3.6 T8 – withdrawal

The review says that "only the closing sentence of `usage-history` speaks of withdrawing consent". That sentence is about the consent for the **names**. So no text says that the usage-history permission itself can be withdrawn. The right to withdraw is minimum content in EDPB 05/2020 para. 64(iv), and para. 116 repeats that it must be told before consent. `docs/metrics.md` also asks for "at any time". SHOULD FIX is acceptable because every text does say how to switch it off; EDPB para. 64(iv) should be added as a source.

### 3.7 T11 – re-ask form

Add the source: decision 5 of the amendment of #543 has the app ask again "naming the folder, the months and the size of what is stored". The recommendation gives months and size but leaves out the folder. The review should say whether the text or the prompt around it carries these three facts.

At version 1 the new-text states cannot occur, so the last point of T11 (trends "stay shown there") matters only from version 2.

### 3.8 T12 – retention

"Nothing is deleted automatically" is not fully true. A complete read of a transcript file replaces the stored slices that the read no longer produces (ADR-0008, amendment of #562), and uninstalling removes the default data folder. Suggested: "There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights." The uninstall part is true for a configured folder only after #597.

### 3.9 T13 – second layer

The gap is real and the source is right: WP260 paras. 35–36 describe layers. The owner placed the point about administrators and backup tools in the README and the user guide (ADR-0021, amendment of #596, "Docs (F4, F21, F23)"), and section 6 allows "the text or its second layer". So it need not be in the text itself. What the text lacks is a link to a second layer. See M6.

### 3.10 T14 – "never used to score or evaluate you"

The app cannot promise this for others: `privacy-review-findings.md` (F4, F21) describes an employer that reads the files. Name the actor: "Session Insights does not use it to score or evaluate you."

### 3.11 T16 – what is kept

Checked against `ContributionRecord.cs`:

- five token fields, by type;
- three cost figures: US dollars, premium requests **and nano-AIU**;
- hook runs **and hook failures**;
- turns of the user, the assistant and subagents;
- a request count on per-model totals.

The proposed wording names only dollars and premium requests. `docs/metrics.md` lists nano-AIU as a third unit that is never added to the others. Suggested: "cost figures (estimated dollars, or the usage units that Copilot reports)".

### 3.12 T17 – no-network test

No test with that name exists. A search of `apps/backend/src` found an HTTP client only in the update check, so nothing found contradicts the claim today. #555 already lists the test in its owner-decision comment of 2026-12-20; the review should say so. "In #555 at the latest" is the review's definition of BLOCKING. SHOULD FIX is acceptable because the wording is not wrong, but the review should say why the label differs.

### 3.13 T18 – "can" (sub-claim rejected)

T18 says that WP260 para. 13 advises against words such as "can". The English original names "may", "might", "some", "often" and "possible". "Can" is not in the list. The first review read the German version, where the first word is "kann", the German rendering of "may". Remove the claim. "Name the agents" instead of "can name" is a style preference. The rest of T18 is right: the default plugin name in the options is `msdc-harness`, and the text does not explain "harness plugin".

## 4. Missed points

| # | Severity | Point |
|---|---|---|
| M1 | BLOCKING (process) | The rewritten texts need a review of their own |
| M2 | SHOULD FIX | The request is not named as consent, and the location sentence of `agent-names` is about something else |
| M3 | SHOULD FIX | The re-ask form is shown when nothing is stored, and is not shown when names are |
| M4 | SHOULD FIX | No planned field records that the re-ask form was shown |
| M5 | SHOULD FIX | The flag confirmation is independent of the folder location |
| M6 | SHOULD FIX | Following every recommendation makes the text much longer |
| M7 | SHOULD FIX | "Your own" is unproven, and "your own user folder" untrue, in the service-account case |
| M8 | SHOULD FIX | Two adopted messages have no wording |
| M9 | NOTE | The GDPR lines leave out named gaps and a required line |
| M10 | NOTE | Sources listed but not used |

**M1 – the rewritten texts need a review of their own.** F1 and the compliance gate are about the *final* wording. The blocking findings change both texts in every variant, so the wording judged here will not be the wording that ships. The review says "Review that wording before it ships" only for T2. It should say so for all changes: F1 stays open until the rewritten texts, with the new appendix, have had the same AI-assisted review and the owner has accepted the outcome.

**M2 – the request is not named as consent, and one sentence is about something else.** Two wording gaps:

- The word "consent" does not occur in `agent-names` at all. In `usage-history` it occurs once, about the names. "Permission" occurs only in "permission denials". "The consequence of granting it" therefore has nothing to refer to. EDPB 05/2020, footnote 38 (to para. 67): "The declaration of consent must be named as such." Suggested opening: "Session Insights asks for your permission to …". The prompt's heading or buttons could also carry this, but they do not exist yet.
- In DefaultFolder and ConfiguredFolder the `agent-names` text says "**Your usage history** is not sent anywhere and not shared". Nothing says it of the names, the field most likely to hold personal or customer names. Both kinds share the constant `NotSent`. Suggested for the names: "These names are not sent anywhere and not shared."

**M3 – the re-ask form is tied to the wrong condition.** This is from reading the code; the flow was not run.

- *Shown when nothing is stored.* The hand-off comment on #555 passes `storedDataExists` while data is held, using `ConsentStateReader.DataHeld`. That is true when only `salt.json` or `cleared.json` is left, as after a Clear. The text then says "What is already stored stays on your computer" while no usage is stored. It is also true for the names question when no names are stored.
- *Not shown when names are stored.* After a lost record the user first answers the history question. From then on a record exists, `agent-names` has no answer in it, and its state is `NotAsked`. The hand-off names only `record-missing`, `record-unreadable` and `new-text-pending`, so the names question after "Keep" would use the normal form and not say that names are already stored. That is the F22 case.
- *Recommendation:* one condition per kind (are there usage rows; are there name rows), passed in every state, with a test for each.

**M4 – no planned field records the re-ask form.** The text shown depends on kind, version, location variant **and** `storedDataExists`. The variants of F5 in the amendment of #596 are default folder, configured folder, synchronised folder and flag with confirmation. Neither F5 nor #615 names the re-ask form, and F5 does not name the synchronised default folder, which the code has. An answer could then not be matched to the exact text shown. EDPB 05/2020 para. 108 says the information given at the time "shall be demonstrable". Add this to T15 and to #615. `ConsentStore_EveryTextVersion_ResolvesToText`, which the review cites for Art. 7(1), tests only DefaultFolder in the normal form.

**M5 – the flag confirmation is independent of the folder location.** The source-folder flags and the data-root flags can be raised together, for example a configured, synchronised data root with a configured source folder. A single "flag" variant next to the four location variants cannot express that. *Recommendation:* keep the four location variants and add the warning and the confirmation as a separate immutable block, recorded separately in the answer.

**M6 – length and layers.** The texts are 194 to 232 words now. The quoted replacement and extra sentences in the recommendations add up to about 290 words over both texts, and the review does not say which matter most. WP260 para. 8 warns of "information fatigue", and EDPB 05/2020 para. 69 accepts layers as a way to be both complete and understandable. EDPB para. 72 says valid informed consent can exist without every Art. 13 element in the request itself, if those are given elsewhere. Suggested split:

- *In the prompt:* what is kept and never kept; that existing sessions are included; what it is used for; where, with the sync sentence; that it is sent to nobody and the makers do not receive it; how to take the permission back and what that deletes; both consequences; own choice, with the link for use at work.
- *In a linked user-guide section:* the full field list (T16), the export and the plain files, administrators and backups (T13), what deleting does not reach (the detail of T7), and the legal basis.

**M7 – "your own" in the service-account case.** The checklist marks "Only your own Claude Code and Copilot CLI sessions" as met. The words are there, but while a source flag is raised the app cannot know that they are true; that is finding F3. The row should refer to T2, and the table of claims should have a line for this claim. Also, the default data root is the local application data folder of the *process* account. If the app runs under another account, "in your own user folder" is untrue for the person who reads it (F3, "Side effect on access"). No finding covers this.

**M8 – two adopted messages have no wording.** The amendment of #596 adopted (a) a plain message after a declined new text, that the earlier permission still applies, with withdraw in the same place, and (b) one neutral line on the Settings card when history is held without a consent record. Both were left to #549 and #555. #549 is closed and `ConsentTexts.cs` has neither. (a) is not needed before version 2; (b) can occur in the first release. The review should list both as not reviewed.

**M9 – the GDPR lines are incomplete.** Section 6 of the review does not say that it adds to section 5 of `privacy-review.md` and does not replace it. It leaves out the named gaps that the amendment of #596 puts in the #555 checklist (F6; F7 and F22), and the line on the classification of text changes that a comment on #555 asks for. It also does not say that the complaint right of Art. 13(2)(d) is left out on purpose, as an owner choice (F11).

**M10 – sources.** The source list names EDPB paras. 42–43, 68, 90 and 113–114 and Recital 32, but no finding cites them. Link them to a finding or drop them. The English WP260 can be downloaded (section 6), so the German version is not needed.

## 5. Section 6 checklist: statuses checked

The statuses not listed here are right.

| Row | First review | This review |
|---|---|---|
| Only your own sessions | met, both | Met as wording; unproven while a source flag is raised (T2, M7) |
| Where; sync variants | `agent-names`: same as `usage-history` | `agent-names` DF and CF: **gap**, the sentence is about "your usage history" (M2). DF, both kinds: gap in the service-account case (M7) |
| What is never kept | `agent-names`: gap | Right, and blocking (3.4) |
| Sends it nowhere, shares with nobody | gap: makers | Right; add online storage (T6) and the names (M2) |
| Switch off at any time | gap | Right; also that no text calls it a permission that can be withdrawn (3.6) |
| Lost-record re-ask with names | gap, not adopted | Two parts. The equal delete choice was not adopted by the owner. *Saying* that names are stored was not rejected, and it stays an open gap (M3) |
| Vague words | met | Right. "Often" occurs only in "how often", a count and not a qualifier |
| Claims untrue in a variant | T1, T5, T7, T11 | Add T16 (session totals are not per file, day and model), T20 (a plain folder named `Box`) and M7 |
| Names asked only after "Keep" | partly | Right, but incomplete. With a lost record and data held, `PromptAsks` is true for `agent-names` before the history question is answered. `GiveAsync` refuses such a give, so the prompt of #555 must keep the order |
| Listed text tests | all five exist | Confirmed |

**Table of claims and tests.** All cited test names exist, except the one the review marks as missing. Two remarks:

- *Names stored exactly as written:* there is partial proof. `Copilot_SkillInvoked_PluginNameKindPlugin` and `Names_PerSlice_SkillCountsSumToSkillInvocations` cover reading, and `Upsert_NameRows_StoredUnderTheMonthOfTheirSlice` compares a stored name with its input. All use simple lower-case names. The proposed `Upsert_Names_StoredVerbatim` should use spaces, capitals and non-ASCII letters.
- *What is stored stays after declining a re-ask:* `Reask_AfterUnreadableOrMissing_DeclineKeepsData` exercises only a missing record and only `usage-history`. "None found" should be "names and the unreadable case not covered by this test".

**Appendix.** All 16 texts match the code. This review rebuilt each text from the string constants in `ConsentTexts.cs` with a separate script, for both kinds, the four variants and the normal and re-ask forms, and compared them character by character. There was no difference.

**Tests run.** The first review ran none. This review ran the consent and folder-flag tests of `Application.Tests` (36 passed) and the consent and snapshot tests of `Infrastructure.Tests` (213 passed), with no failures.

## 6. Source check

The sources were downloaded for this review and converted to text locally, so paragraph numbers were read in the documents themselves.

| Citation in the first review | Result |
|---|---|
| GDPR Art. 4(11) (informed, specific) | Correct |
| GDPR Art. 7(3) (told before consenting) | Correct: "Prior to giving consent, the data subject shall be informed thereof." |
| GDPR Art. 12(1) (plain language) | Correct |
| GDPR Art. 13(1)(a), (c), (e); 13(2)(a), (b), (c) | Correct; 13(2)(c) has "at any time" |
| GDPR Recital 42 (controller's identity) | Correct |
| EDPB 05/2020 para. 62 | Correct |
| EDPB 05/2020 para. 64: purpose, (i), (iii) | Correct; the purpose is item (ii), and the right to withdraw is item (iv) |
| EDPB 05/2020 para. 67 (plain language) | Correct |
| EDPB 05/2020 paras. 42–43, 68, 90, 113–114 | Exist and fit the subject, but no finding uses them (M10) |
| WP260 para. 13 on "can" | **Wrong** (3.13) |
| WP260 paras. 35–36 (layers) | Correct |

WP260 para. 29 also answers part of an open point in the ADR-0021 amendment of #611. It names corrections of "misspellings, or stylistic/ grammatical flaws" as changes that are not material, and a change of purpose, of controller or of how rights are exercised as changes that always have to be communicated. That concerns privacy notices, not consent requests. It is offered as input for the owner, not as a finding on the texts.

**Not verified:**

- The EUR-Lex HTML address returned an empty response here too. The Publications Office copy of the Official Journal text was used; corrigenda were not checked.
- The EDPB file is version 1.1 (adopted 4 May 2020). The EDPB page for these guidelines, read through a tool that summarises pages, mentioned no newer version.
- How far back Copilot CLI keeps sessions.
- National law and case law.
- The prompt, the card and the API, which do not exist yet. M3 is therefore about the planned flow.

## 7. Sentences on sufficiency or compliance

No sentence in the first review says that consent is a sufficient basis, or that the app or a text is compliant or lawful. The banner, the provenance and section 6 say the opposite clearly. Three places could be misread and are easy to tighten:

1. Section 3, "What the texts do meet". Suggested: "Checklist points where no gap was found".
2. Section 6, lines such as "Art. 6(1)(a), no storage before consent: `Store_WithoutConsent_CreatesNoFileOrFolder`". An article followed by a test reads as if the test proves the article. Suggested: "Supporting test for …", and repeat in the pull request body that a test shows behaviour, not that a legal requirement is met.
3. Section 1, "whether F1 and the compliance gate of #555 are met is for the owner, after the second review". Add "and after the changed texts have been reviewed again" (M1).

## 8. Limitations

- **This is an AI review of an AI review.** Both reviewers are Claude models, and so were the earlier ones. A clean context lowers shared blind spots but does not remove them. A privacy professional may weigh points differently.
- The severities are this agent's judgement of what should block #555, not a legal threshold.
- Code was read where a finding or a missed point depends on it. This is not a code review and not the review gate of a pull request.
- The suggested sentences are drafts. They need the owner's choice and, once chosen, the review of M1.

## 9. Sources

Fetched on 2026-12-21:

1. Regulation (EU) 2016/679 (GDPR), Publications Office copy: https://publications.europa.eu/resource/celex/32016R0679
2. EDPB, Guidelines 05/2020 on consent, version 1.1: https://www.edpb.europa.eu/system/files/documents/files/file1/edpb_guidelines_202005_consent_en.pdf ; page: https://www.edpb.europa.eu/our-work-tools/our-documents/guidelines/guidelines-052020-consent-under-regulation-2016679_en
3. Article 29 Working Party, Guidelines on transparency, WP260 rev.01, **English**: https://ec.europa.eu/newsroom/article29/document.cfm?action=display&doc_id=51025
4. The same, German version, used to trace the citation in T18: https://tlfdi.de/fileadmin/tlfdi/themen/20180411_wp260_rev01.pdf
5. Claude Code settings reference, `cleanupPeriodDays`: https://code.claude.com/docs/en/settings-reference.md

Repository, at commit `28c3d49`:

- `ConsentTexts.cs`, `Consent.cs`, `IConsentGate.cs`, `FolderFlags.cs`, `ContributionRecord.cs`, `NameRecord.cs`, `ConsentService.cs`, `ConsentRecord.cs`, `ConsentStateReader.cs`, and the parts of `SnapshotFiles.cs` and `SessionInsightsOptions.cs` named above;
- `ConsentRulesTests.cs` in full, and the parts of `ConsentServiceTests.cs`, `SnapshotStoreTests.cs`, `ClaudeContributionTests.cs` and `CopilotContributionTests.cs` named above;
- section 6 and the checklist of `privacy-review.md`, `privacy-review-findings.md`, parts of `second-review.md`;
- the amendments of ADR-0021, and the sections of ADR-0008 on retention, back-fill, names, Clear and withdrawal;
- searches, not a full reading, of `docs/metrics.md`, `README.md`, `docs/user-guide.md`, ADR-0017 and ADR-0029;
- issues #511, #555 and #615 with their comments, and the titles and states of #70, #72, #550, #597 and #598.
