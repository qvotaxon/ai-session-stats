AI-assisted review, not a privacy officer or lawyer.

Performed by a fresh MSDC planner agent (model: Claude Opus 5.6) on 2026-12-24, orchestrated by a local agent (model: Claude Sonnet 5.6). The findings are published unchanged. Reviewed commit and SHA-256 pins: below. Texts and reviewer questions: [f1-texts-appendix.md](f1-texts-appendix.md). Sources:

- https://www.edpb.europa.eu/system/files/documents/files/file1/edpb_guidelines_202005_consent_en.pdf
- https://ec.europa.eu/newsroom/article29/redirection/document/51025
- http://publications.europa.eu/resource/celex/02016R0679-20160504
- http://publications.europa.eu/resource/celex/32016R0679

# F1: review of the consent texts and screens (#653)

- Reviewer: Claude Opus 5.6 (an AI model), in a session that wrote none of these texts.
- Date: 2026-12-24.
- This is not legal advice. It does not say whether consent is a sufficient basis, and it does not say that the app meets any law.
- Reviewed commit: `749df317f21671a36725fd68e7575cc8e15839ca`.

## 1. Result

| Severity | Count |
|---|---|
| BLOCKING | 2 |
| SHOULD FIX | 14 |
| NOTE | 16 |

- **B1:** the stated purpose does not cover all the figures that are stored.
- **B2:** the promise that a stored session of the app itself is removed at the next run is untrue when its transcript is already gone.

Most of the texts hold up: they are open about what is stored, where, for how long, and what deleting does not reach, and the two answers get equal weight. The first repairs to make are the ones inside the pinned consent texts (B1, B2, S1 to S4 and S10 to S12), because those become expensive after the first non-preview release. S5 to S9, S13 and S14 are mostly in the screens around them.

## 2. What was reviewed, and how

**Order.** (1) My own pass over texts and screens, against the checklist (section 6 of `docs/privacy/privacy-review.md`) and the primary sources. (2) The answers to the 13 questions of the bundle. (3) Only then the earlier reviews, in a separate section.

**The pass was not fully blind.**

- I read the questions before I wrote the findings down. Findings that a question led me to, or that rest on behaviour a question states, are marked "(question N)".
- The checklist and the ADR-0021 amendments, which I needed for step 1, mention finding numbers of the earlier review (F1 to F28).

**Severity.**

- **BLOCKING:** a consent text is untrue in a known case, or misses something the sources treat as part of specific and informed consent, and I found no recorded decision about it. Settle it before the first non-preview release. From then on a text is immutable (ADR-0021, amendment for #611, decision 8), and a correction (M8) puts a new question to everybody.
- **SHOULD FIX:** a real gap or a misleading text, with a clear repair.
- **NOTE:** a smaller point, or a recorded decision that I only name.

**Source abbreviations.** "EDPB n" is paragraph n of EDPB Guidelines 05/2020 (v1.1). "WP260 n" is paragraph n of the transparency guidelines WP260 rev.01. "Art." and "Recital" are of the GDPR. I read every cited paragraph in the text of the source itself.

### Pins

The SHA-256 values are those of the bundle, which says that all of them equal the pins in the repository. I had no shell and could not recompute them.

| Text | Variant | Form | SHA-256 |
|---|---|---|---|
| usage-history 1.1 | DefaultFolder | normal | `eccfbe02731eec7ad9fe934454b8d35e0c51db47be11f18a4b15e3c9eca481f3` |
| usage-history 1.1 | DefaultFolder | stored-data | `f69f4bfc5b03f8fa77238d546fa58dc1aaaa749c5056d36e8d0802f1a1e08092` |
| usage-history 1.1 | ConfiguredFolder | normal | `f6911aae754ba72ee0e3a5db94b39c346e4f3983dd9daa397bcfd68f50cc9f16` |
| usage-history 1.1 | ConfiguredFolder | stored-data | `1eabc3f433380f7c30cf395853ee343ea0a6568f4a276340ea62468a3bb82127` |
| usage-history 1.1 | SynchronisedFolder | normal | `6be49a3301d78ccc05a826b48052b93ebd69c00128a48c5457f1c40df057b688` |
| usage-history 1.1 | SynchronisedFolder | stored-data | `c2d21de946db5c3bdf45fd0b8549174d97ff4b37043710ca71a14a269c284831` |
| usage-history 1.1 | SynchronisedDefaultFolder | normal | `225609b563f9090b7bd07bbdd6a2ceb90f9cdac48e756f04f4e5a80582c3c4a0` |
| usage-history 1.1 | SynchronisedDefaultFolder | stored-data | `f10e3c7f667a66a38fefcf45fdd80c0064fbf152046f940db9218d265df5a845` |
| usage-history 1.1 | NetworkFolder | normal | `685e3f011323835533ee88aefabfbccf3783e460b1a61bd1d350530c966919fa` |
| usage-history 1.1 | NetworkFolder | stored-data | `beb874e410234ce8af926a7c65e0037da018dc950fe4ec884043dd35247cc720` |
| usage-history 1.1 | NetworkDefaultFolder | normal | `ccf95dfd16ed0872484cb365d41972f7b3f7c326e94278bf537c0a6f3b1e3319` |
| usage-history 1.1 | NetworkDefaultFolder | stored-data | `545861dca5069438f665fd6acf3ca7e898fa276c7fb63e35cace382d3c3ee89c` |
| agent-names 1.1 | DefaultFolder | normal | `398b09ec3eae1c24b85f376bc2643186822d932654ed4003dd4bcfe4bc6a9ef6` |
| agent-names 1.1 | DefaultFolder | stored-data | `7c785ad274690d3387988df963c239415aed8ce093d6a1e634f275387eb21aa2` |
| agent-names 1.1 | ConfiguredFolder | normal | `ef34eaccc7c42ad9a347cfbea94fb14816305d3384fdd27e474ee7b3aba67df5` |
| agent-names 1.1 | ConfiguredFolder | stored-data | `0891586d65fa1efac7bc6bc8e2b1deb200e461b25104ed1e18846f180780daa4` |
| agent-names 1.1 | SynchronisedFolder | normal | `9b7b73c6b55f70fcf0e544d818495f8556f5140a1db643ec535c6c8a14d142db` |
| agent-names 1.1 | SynchronisedFolder | stored-data | `1eb8e5c1e357b158af6670c7d3bf80c7ae37463d72dc04e8e108e819867f63d3` |
| agent-names 1.1 | SynchronisedDefaultFolder | normal | `aefe1e729083ec0b6ee6e9ac7cfeb211166e64826748d74b59a8bfca49a0db1d` |
| agent-names 1.1 | SynchronisedDefaultFolder | stored-data | `32ca13e1a26d64b1c7714831a52f57d0bfc0b90ec0d4e7f0c56be64b1b0ace8b` |
| agent-names 1.1 | NetworkFolder | normal | `26a39d962a6e3aa4a42b058b8fbb10fa4fb923e2fcf6d209223c3e59d164d47b` |
| agent-names 1.1 | NetworkFolder | stored-data | `68e61cbb3654d1720217afb59d076d81d463310aab871d97d506b2628c2292e4` |
| agent-names 1.1 | NetworkDefaultFolder | normal | `05cb2474114ab36e3db1fd1ab4e9098a9f1508fdbedff3f02b429cea9ef8f2fd` |
| agent-names 1.1 | NetworkDefaultFolder | stored-data | `1f824c089a52556383822e2338530064587e8ac961db425332b863513d9f9435` |
| Own-sessions block, usage-history 1.1 | | | `079c8663e043a3d600802a09fe5b65058f84280fe73ab3ec0304a12351c83c78` |
| Status message `CannotSwitchOn` | | | `ff4569ad746a48187d0f192f7213f37e67d96d2704b1c8d8fd9802266370e42a` |
| Status message `CannotCheck` | | | `3e6041048788ef7ba271e25a43f515b746d9ed17a77ca42c12f921b4e43df3ab` |
| Status message `Paused` | | | `4a59aaa740fe6f80d784edb101f26fa3b628ee74257ceb7b22be56d421d047d0` |
| Status message `Resume` | | | `68cc7fca4b21d7b4d150c1e07ccb5a1506271bb7480083f5b708398a754c6eda` |
| Status message `NotWhilePaused` | | | `aec61c8376b621cfd8cb1f095625ee6678f7d7aada16dcc8f5fbf28505a41ffa` |
| Status message `StoredWithoutRecord` | | | `444fd1a7b211ea46023fbf8bb32564d222b5822a55d59a82b4ed8dbe75c6e516` |
| Status message `RecordLost` | | | `08ec87ce669b7d7d894169b5312eba13f4c9cfc0692cb78029804fc25e9e8ffd` |
| Status message `NamesRecordLost` | | | `cd4e2a5554f29f865742054c98b91fe60599e3b36f8d563e574342e84b990d8e` |

## 3. Findings of my own pass

### BLOCKING

**B1. The stated purpose does not cover all stored figures.** (questions 1 and 2)

- Where: `usage-history`, all 12 texts, "What it is used for" and "What the Trends page shows"; also the "Purpose limitation" line in the README.
- What is wrong: the only purpose given is showing usage over time on the Trends page. The second layer then says that other figures are kept too and that no page shows their stored history. These are turns, hook runs and failures, permission denials, premium requests, costs, usage units, requests, and the versions of the CLI and of the harness plugin. The text is open about keeping them, but gives no reason. "They are in the copy you can save" says where they are, not why they are kept. Turns and permission denials are also about what the user did, not only about the tools.
- Source: Art. 5(1)(b) and (c), Art. 6(1)(a); EDPB 55 to 58, 61 and 64(ii); WP260 12 and 36.
- What would resolve it: do not store a figure until a page uses it; or give each group a specific purpose that is true today, in the first layer. "For a later page" is weak, because a new purpose needs a new question anyway (EDPB 58, 90). Correct the README line in the same change.

**B2. "If one was stored, it is removed the next time" is untrue in a known case.** (question 3)

- Where: all 24 texts, "Which sessions are included".
- What is wrong: the text promises, without exception, that a stored session which Session Insights started itself is removed at the next run. According to question 3 the removal works from the sessions in the index at that moment, so a session whose transcript is already gone stays stored. I did not check that behaviour in the code. The one exception the text names (paused storing) makes the promise look complete.
- Source: Art. 5(1)(a), (d) and (e); WP260 10 and 12.
- What would resolve it: make the removal work without the transcript, or state the exception, for example "unless its transcript is already gone; then it stays until you clear the history or switch this off". Such a session is outside what the text says is included, so the repair in the code is the better one.

### SHOULD FIX

**S1. Nothing says that taking the permission back does not affect what was done before.**

- Where: all 24 texts, the user guide and the README. I searched the given files and found no such sentence for the user.
- What is wrong: Art. 13(2)(c) names this next to the right to withdraw, and Art. 7(3) says the person must be informed "thereof" before consenting. The EDPB's minimum list has only the right to withdraw (EDPB 64(iv)), and EDPB 72 accepts that other information stands elsewhere; here it stands nowhere. How far "thereof" reaches is a legal question.
- Source: Art. 7(3), Art. 13(2)(c); EDPB 64, 72, 116 and 117.
- What would resolve it: one neutral sentence in "Switching it off" or in the second layer, for example "Taking it back does not change what was done with the figures before that." It avoids the word "lawful", which the checklist bans. It is cheap now and material later.

**S2. That others can read the files is only in the second layer.**

- Where: all 24 texts, "Who can read the files"; most visible in DefaultFolder.
- What is wrong: on a computer managed by an employer, administrators and backup tools can usually read the files. That is the consequence most likely to surprise a user at work. The first layer says "in your own user folder" and "shares it with nobody", which points the other way. The synchronised variants do name the cloud copy in the first layer, but not who can read it there.
- Source: WP260 10 and 36; Recital 39; Art. 5(1)(a).
- What would resolve it: move one sentence up, for example "On a computer that someone else manages, administrators can usually read the files." The checklist allows either layer, so this is advice that goes further than the checklist.

**S3. The pointer for use at work is not a link.**

- Where: all 24 texts, first paragraph; screens `prompt-normal`, `prompt-names`.
- What is wrong: the text names a section of the user guide, but the prompt has no link and no other way to open it. The user must close the question to look it up, and closing counts as an answer (see S8).
- Source: WP260 11 and 33 (a direct link, or an active way to the information).
- What would resolve it: a link under the text that opens the guide without closing the dialog, or the essence of the section in the second layer.

**S4. The advice about names comes too late, and the permission cannot cover other people.**

- Where: `agent-names`, all 12 texts, "What it covers".
- What is wrong: the text tells the user not to use personal, customer, health or religious terms in names. Two sentences later it says that earlier sessions are included. Names already in the transcripts are stored at once, and the user sees them only afterwards. Names can also come from someone else, such as a shared plugin. The user's own permission cannot stand in for a third person's, and a name with health or religious content falls under stricter rules, with explicit consent as one of the exceptions.
- Source: Art. 4(1), Art. 9(1) and (2)(a), Art. 5(1)(c); EDPB 91 to 93; WP260 10.
- What would resolve it: say that names already in the transcripts are stored too, and what to do if one holds such a term (answer Do not keep, or switch off). Better: show the names first, or let the user leave one out.

**S5. The Clear confirmation is incomplete and partly untrue.**

- Where: `apps/frontend/.../cardRules.ts` (lines 76 and 77) and the Clear row in Settings; screen `card-clear-confirmation`.
- What is wrong: (a) it says that all stored usage history is deleted and gives months, rows and size, but not that the stored names go too. The `agent-names` text and the README say that they do, and the confirmation for a lost record does name them. (b) "Older sessions will not be added later" is untrue after switching off and on again: the consent text and the user guide say that everything the transcripts still hold is then stored again.
- Source: Art. 5(1)(a); WP260 12 and 35 (layers must agree).
- What would resolve it: "This deletes all stored usage history and names: ... Older sessions are not added again unless you switch usage history off and on." Add the names to the row text as well.

**S6. The message after Keep for names contradicts the text.**

- Where: `ConsentCardDialog.tsx`, line 15: "Names are kept from now on."
- What is wrong: names from earlier sessions are stored as well.
- Source: Art. 5(1)(a); WP260 12.
- What would resolve it: "Names are kept, also from earlier sessions."

**S7. After a changed text, the screens do not say that the earlier permission still applies.**

- Where: Settings card, "Off: the text has changed and waits for your answer." and "Off: you did not accept the changed text."; Trends, "No new history is kept until you answer in Settings."
- What is wrong: in both states the earlier permission still applies, the data stays and Trends stays shown, yet the card says "Off". The Trends line is wrong after a decline, because the user has then answered. ADR-0021 (amendment for #596, F6) adopted a plain message that the earlier permission still applies, as a requirement. I did not find it in the given texts. The states cannot occur before a second text version exists.
- Source: Art. 7(3), Art. 5(1)(a); EDPB 116.
- What would resolve it: words such as "Paused: your earlier permission still applies and the stored history stays. Switch off to delete it.", and a separate Trends line after a decline. It must be there before a version 2 ships.

**S8. Closing the question counts as "Do not keep", and the question does not say so.**

- Where: the prompt, all variants; the user guide does say it.
- What is wrong: X and Esc record a decline. For the user that is the safe side. But the record then says that a choice was made, and the question does not come back, while the user may have meant "later". The Settings card then states "you chose not to keep this".
- Source: Art. 5(1)(a) and (d); WP260 10. The sources ask for a clear act for a yes (EDPB 75 to 79), not for a no, so this is about honesty and not about validity.
- What would resolve it: one line near the buttons, "Closing this counts as Do not keep; you can change it in Settings."

**S9. The message at an unticked own-sessions box invites ticking, not a true statement.**

- Where: the prompt with the own-sessions block, "Tick this box to keep your usage history."
- What is wrong: the box is a statement of fact (checklist, F3) and protects other people. The message presents it as a step to get the feature.
- Source: checklist, F3; Art. 5(1)(a); by analogy EDPB 75 to 79.
- What would resolve it: "Tick this box only if it is true. Without it, no usage history is stored."

**S10. The export sentences each describe half of the file.** (question 4)

- Where: all 24 texts, "Save a copy".
- What is wrong: according to question 4 there is one file with the rows, the name rows and the answers. The `usage-history` text says "a copy of the stored figures and your answers"; the `agent-names` text says "a copy of the stored names and your answers". A user who shares the file for its figures shares the names too. The sentence on the card ("everything stored") is right.
- Source: Art. 12(1), Art. 5(1)(a); WP260 35.
- What would resolve it: the same sentence in both texts: "You can save one file with the stored figures, the stored names if there are any, and your answers."

**S11. The folder codes and their key stay after withdrawal, without a reason.** (question 6)

- Where: `usage-history`, "What stays after deleting"; the own-sessions block, last paragraph.
- What is wrong: the text says openly that they stay until uninstall, but not why.
- Source: Art. 5(1)(c) and (e), Art. 17(1)(b) and (3); EDPB 106 and 107 (proof is kept no longer than strictly necessary for a legal obligation or legal claims).
- What would resolve it: delete the codes and the key when the permission is taken back, and keep only that a confirmation was given and when. Otherwise give the reason and an end in the text.

**S12. In a synchronised folder the key lies next to the codes it protects.** (question 9)

- Where: SynchronisedFolder and SynchronisedDefaultFolder, "Where it is kept" and "What stays after deleting"; the same holds for the key of the project codes.
- What is wrong: pseudonymisation needs the additional information to be "kept separately". Here the codes and both keys go to the same cloud, and folder locations are easy to guess. Whoever holds the copy can test guesses. The text calls it "a code made from the folder's location, not the location itself", which sounds safer than it then is.
- Source: Art. 4(5), Art. 5(1)(f); WP260 10.
- What would resolve it: keep the keys outside a configured or synchronised data folder; or say in these variants that the keys are copied too, so that someone with the copy can check whether a code belongs to a folder they know.

**S13. The Trends page is silent about data that is still stored.** (question 13)

- Where: `TrendsView.tsx`, "Usage history is off, so no trends are shown."; screen `off`.
- What is wrong: the sentence is true, but in the state without a permission on record it suggests that nothing is there. Home and Settings do say that data is still stored.
- Source: Art. 5(1)(a); WP260 10 and 35.
- What would resolve it: in that state only, add "Usage history is still stored. Settings has the choices."

**S14. Data without a permission on record is kept without an end.**

- Where: the notices for a lost record (`RecordLost`, `NamesRecordLost`, `StoredWithoutRecord`); ADR-0021, amendment for #711.
- What is wrong: the owner decided that nothing is deleted until the user chooses, and left open whether that is acceptable, pointing to this review. The notices are clear and offer removal first, and nothing new is stored. But as long as the user does nothing, data stays for which no permission can be shown.
- Source: Art. 7(1), Art. 5(1)(e) and (2); EDPB 104 to 108.
- What would resolve it: a decision on an end, for example removal after a stated period in which the notice was shown, and that period in the notice. Whether an open end is acceptable is a legal question that this review cannot decide.

### NOTE

- **N1. No controller, and no list of rights.** The texts name no controller, contact point, right of access or erasure as such, or right to complain. EDPB 64(i), WP260 36, Recital 42 and Art. 13(1)(a) and (2)(b) and (d) ask a controller for these. That no controller is named is a recorded decision (ADR-0021, amendment for #596). Who the controller is, at home and at work, is a legal question. For work use, the guide's section could say that the employer has to give this information.
- **N2. No time limit and no reminder.** The texts say it plainly in both layers, so it is not hidden. Recital 39 asks for time limits or a periodic review, and EDPB 111 recommends refreshing consent as good practice. A yearly line in Settings ("You gave this permission on ...") would be enough. Trigger: the first anniversary of the first release.
- **N3. The purpose depends on the second layer.** "More information says which" sends the user on for part of the purpose. This goes away if B1 is solved by storing less (EDPB 64, 67 to 69; WP260 36).
- **N4. Length and terms.** The first layer fills more than the height of a normal window in the screens. "Hook runs", "usage units" and the sentence on technical fields are hard, even for this audience (WP260 8, 9 and 13; EDPB 67 and 69). See the answer to question 5.
- **N5. The names question asks for more than is stored.** It asks for names of agents, subagents, skills and plugins; the second layer says that agents are named only as subagents in this version, and plugins only for Copilot CLI. The purpose sentence does not mention agents. Ask only for what is stored now (Art. 5(1)(c); EDPB 56).
- **N6. "No new names are stored" in the normal form** reads as if there are old names. "No names are stored" fits when nothing is stored.
- **N7. How long Claude Code keeps transcripts is missing.** The checklist asks for "30 days unless you changed it". The text says "as far back as Claude Code and Copilot CLI still keep them", which is true, but gives no idea of the size.
- **N8. The withdraw confirmation does not repeat that copies and backups stay.** The consent text says it, and the confirmation for a lost record does so too. Screen: `card-off-confirmation`.
- **N9. "Give permission again"** assumes an earlier permission, while the record may hold a decline. "Give permission" is always true.
- **N10. The Settings row keeps saying "Switching off deletes the stored history" when it is off.** Screens: `card-not-given`, `card-held-names`. In the second one "40 stored name rows are held" does not say until when.
- **N11. The visible version is "Version 1"; the record is 1.1.** Proof of what was shown (EDPB 108) then rests on the stored revision. That works as long as the revision really is stored with each answer.
- **N12. The README says "Full GDPR compliance is a ground rule".** It is a rule of the project and not a claim about the app, but a quick reader can take it for one. Its table also names no costs, hook figures or permission denials.
- **N13. Two lines on Trends come close to a judgement:** "makes the work worse" and "wastes tokens". They are about gaming a figure and not about the user, so I read them as inside ADR-0029.
- **N14. "Harness in effect" shows an axis up to 400% for a share** when all values are 0 (screens `figures`, `names-off`). A share cannot exceed 100%.
- **N15. The figures beside a names question are those of the usage history** (folder, months, size) and not of the names. The user cannot see there how many names are stored.

- **N16. "Names come from your transcripts and are not stored" on Trends** is about project names. On the same page, names of skills, subagents and plugins are shown that are stored, with permission. "Project names come from ..." is unambiguous. (Noticed late: after I had opened the earlier material, while checking the screens again.)

### What holds up

- "Keep" and "Do not keep" have the same shape, size and weight in light and dark; nothing is chosen in advance (EDPB 79; checklist).
- Names are a separate question, asked only after Keep (EDPB 42 to 44).
- The own-sessions box is not ticked, and stands apart from the buttons.
- Giving and taking back happen on the same card; taking back costs a switch and one confirmation (EDPB 113 and 114).
- Withdrawal deletes the data and says so (EDPB 117 and 119).
- "What happens if you say no" is neutral, and the rest of the app keeps working (EDPB 46 to 48).
- The six folder variants each describe their own place of storage. The synchronised variants name the cloud copy in the first layer.
- I found no claim of encryption, anonymity or never connecting, and no statement that consent is enough.

## 4. Screens

Seen: 37 of the 86 screenshots, at least one of every screen kind in the three sets; the others are the same screens in another theme or density. The set is not tied to one commit.

- Where text could be read, it equals the text files. I compared by eye, not character by character.
- In the shown example of `prompt-stored`, the box names a folder outside the user folder, while the text below it says "in your own user folder". The data is made up, so this is probably only the example. Check that the variant always follows the folder shown.
- `prompt-more-information`: the second layer is one long grey column. I did not measure contrast.

## 5. Answers to the questions

Behaviour is taken from the questions themselves, which say that it was not checked again. I did not check it either.

1. **Stored figures that no page shows.** They do not fit the stated purpose, and the text gives no other. See B1. Data minimisation asks what each figure is needed for; "it may be useful later" does not answer that (Art. 5(1)(b) and (c); EDPB 56 to 58).
2. **`harnessVersion`.** The same finding. The text names it, but no page shows it: the info text of "Harness in effect" even says that no harness version is named there. Whether the harness was in use has a purpose; its version has none yet.
3. **The app's own sessions whose transcript is gone.** The sentence in the texts is untrue in that case. See B2.
4. **The export sentences.** Each is true about its own half and silent about the other half. See S10.
5. **Length and layers.** Two layers with the essentials first is what WP260 35 and 36 and EDPB 69 describe, and the short labels help. The first layer is still long for a question that opens by itself (Recital 32: not unnecessarily disruptive). I would not aim for a word count but move things: shorten "What it covers" to the groups of figures and leave the full list to "Everything that is kept"; bring the sentence on who can read the files up (S2). Storing less (B1) shortens both layers. I did not count the words.
6. **The hash after a withdrawal.** I see no reason in the given files. EDPB 107 limits proof after the end of the processing to what is strictly necessary for a legal obligation or legal claims. The answers themselves, with their dates and versions, are easier to defend than the folder codes and the key. Advice: delete codes and key at withdrawal (S11). Whether proof is needed after that, and for how long, is a legal question.
7. **Must the text say that a hashed record is kept?** Yes, and it does: in the second layer under "What stays after deleting" and in the own-sessions block, where the user decides about it. The plain word "code" is fine. Keep both places (Art. 13(1)(c) and (2)(a); WP260 10). The reason is missing (S11).
8. **A folder that belongs to someone else.** The code can relate to that person when the location or the owner identifies them, for example a user name in the path (Art. 4(1) and (5)). A keyed hash is pseudonymous, not anonymous. The user's permission does not cover that person. The amount of data is small and nothing leaves the computer, but the record exists because the app could not tell whose folder it was. Advice: keep the code only as long as it is needed to recognise the folder, and delete it at withdrawal. Whether the household exemption applies, or another basis is needed, is a legal question.
9. **The key in a synchronised folder.** The key then gives little protection against whoever holds the copy. See S12.
10. **Own sessions during a pause.** `Paused` and the second layer both say that these sessions stay, and that Clear and switching off still work. No further sentence is needed. A pause has no end, though, so storage limitation (Art. 5(1)(e)) depends on the user. Removing data is not storing data, so consider letting this removal run during a pause as well. The exception of question 3 applies here too.
11. **The confirmation in its own field.** No, it does not change what Art. 7(1) asks. What counts is that it can be shown what the person saw and did (EDPB 104 to 108). A separate field is even clearer, because the confirmation is a statement of fact and not a consent. Conditions: the record shows which version and revision of the block was shown. The block is pinned with `usage-history` 1.1, so a change of the block must raise that version or revision.
12. **The sentence for the ADR-0021 amendment.** It holds against both paragraphs.
    - WP260 29 is about changes to privacy statements and notices. It names corrections of misspellings and "stylistic/ grammatical flaws" as not substantive or material.
    - EDPB 110 says nothing about editorial changes. It says that the original consent no longer holds when the processing operations "change or evolve considerably". A search of the whole EDPB text for words such as editorial, spelling, grammatical, stylistic and wording found no exemption; the one hit on "editorial changes" is about the guidelines' own update.
    - So the editorial path is an inference, as the sentence says. Two additions would make it more exact: name EDPB 90 as well (new consent when purposes change or are added), and say that WP260 29 gives examples only. Those examples cover spelling, style and grammar. Editorial classes that go further (E4, aligning a variant with the others; E5, renaming a page or control; E6, the version marker) do not rest on those examples but on the project's own one-sentence test.
13. **The Trends sentence with stored data and no permission.** True but incomplete. See S13.

## 6. Relation to the earlier reviews

Written after sections 3 to 5. I read the first review of the texts (2026-12-21, version 2.1), its second review, the issue text and comments of #634, and a one-line note with the owner's decision on the scope of this review. The findings above were not changed because of them, apart from N16, which says so itself. "T" numbers are from the first review, "M" numbers from the second.

**Decisions I learned of only here**

- **B1.** The owner decided on 2026-12-22 that the figures no page shows stay stored, and left the judgement on data minimisation to this review. For `harnessVersion` the reason given is that the harness page shows figures per version from the current transcripts. That explains reading the version, not keeping its history. By my own definition B1 needs "no recorded decision"; this one is about scope and refers the question back, so B1 stays BLOCKING. The owner can settle it by storing less or by giving a purpose.
- **S7.** The owner accepted that there is no message for a declined new text yet, because it can occur only from version 2. That fits the last line of S7. It is therefore not work for the first release, but a condition for a second text version.

**Earlier points that the current texts have taken up**

- T1 (Trends pages now exist), T2 and T27 (own-sessions block, separate from the variants), T3 (earlier sessions included), T4 (makers, online storage, use at work), T7, T8, T9, T10, T12, T14, T15, T19, T20, T22 and T24: I saw the new wording in the texts.
- T5: the network variants exist, and the second layer says that files go where another copying program sends them. An undetected sync client still gets the first layer without a warning; S2 would help there too.
- T13: export, readable files and administrators are in the second layer, also for a network folder. S2 asks for one sentence of that higher up. The earlier reviews and the checklist accept the second layer; I am stricter here.
- T16: the full list is in the second layer, without "estimated dollars", because the owner says that no dollar amount is stored.
- T18 and T29: the second layer now explains the harness plugin and says which Windows account the user folder belongs to. T30: the muted line was replaced by the notice of #711; the message after a declined new text is S7.
- T17 (a test that nothing is sent) and T21 (a code comment): not checked; the bundle has neither.
- T11, T25 and T26 are about the form shown and the record of it. The wording is there. Whether the right form shows in each state is behaviour that I did not test.

**Where I differ or go further**

- **New compared with the earlier reviews:** B2, S1 (both reviews cite Art. 13(2)(c), but only for "at any time"), S3 to S6, S8 to S10, S12 and S13. Most of these concern screens or sentences that did not exist then.
- **N7 (30 days).** The second review found that the number can be too low, because some sessions are kept longer. That is a good reason to leave it out. N7 then needs no action, only a changed checklist.
- **T28 (length).** The texts are now much longer than the 194 to 246 words of that time. The two layers are the answer the owner chose; N4 and the answer to question 5 say what could still move.
- **T23.** This document is meant as the review T23 asks for. Whether it closes F1 is for the owner. A changed text needs a review again.
- **WP260 29.** The second review read this paragraph in the same way as the answer to question 12.

The earlier reviewers and I are all Claude models. Agreement between us is therefore weaker evidence than it looks.

## 7. What could not be verified, was not read, or cannot be decided

**Not verified**

- The SHA-256 values and the statement that the texts match the code at the reviewed commit. I had no shell and read only the bundle.
- All behaviour of the app. I ran nothing. Behaviour in B2, S10, S11, S12 and the answers comes from the questions, the ADR amendments and the texts themselves.
- That Session Insights sends nothing. No test of it was in the bundle.
- That the screenshots show the reviewed commit. The bundle says that they are not tied to it.
- Contrast, keyboard order and screen reader output.

**Not read, or read only in part**

- 49 of the 86 screenshots (other themes and densities of screens I did see).
- The rendered copy of the texts, `docs/privacy/consent-texts-v1.md`: I read its introduction, its first text, its headings and the status messages, and did not compare the rest with the pinned texts.
- The EDPB guidelines outside paragraphs 14 to 49, 54 to 93 and 95 to 124, and WP260 outside paragraphs 7 to 16 and 25 to 42; there I only searched for words. Of the GDPR: Articles 4 to 20 and Recitals 32 to 45.
- National law, case law and guidance from national authorities.

**This review cannot decide**

- whether consent is a sufficient basis, at home or at work;
- whether consent is free when an employer provides or manages the computer (EDPB 21 and 22);
- who the controller is, and whether the household exemption applies;
- whether the record of answers is enough for Art. 7(1);
- how long proof has to be kept after a withdrawal;
- whether keeping data without a permission on record, without an end, is acceptable;
- whether the review gate F1 is met. That is for the owner.
