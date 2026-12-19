# ADR-0021 – Store developer-insights data in a SQLite database next to the metric JSON-lines files

## Status

Accepted (2026-12-11). The owner accepted it, and no privacy review or legal check was done (see item 8 of the decision).

## Prologue (Summary)

In the context of the developer-insights epic (#247), which must store per-prompt records, mutable user-entered data, derived records that refer to each other and machine records next to the metric contributions of ADR-0008, facing crash safety for a Scheduled Task that can be killed mid-write, transactional updates across related records, schema evolution, and the privacy limits of ADR-0017, we decided for a hybrid in which ADR-0008's monthly JSON-lines files keep the immutable metric records (now including per-prompt records) and one SQLite database through `Microsoft.Data.Sqlite` holds the user-entered, derived and machine records, with free text encrypted per field for the Windows user, every record kind carrying a stated retention and a Settings action that deletes it, to achieve atomic updates, versioned migrations and a deletable, minimal footprint of personal data without changing the part of ADR-0008 that already fits, accepting two new packages that the owner approved for this design and that #252 adds (`Microsoft.Data.Sqlite`, which brings the `SQLitePCLRaw.bundle_e_sqlite3` native bundle by default, and `System.Security.Cryptography.ProtectedData` for DPAPI), a lawful basis the owner chose without a privacy review, two stores to explain and to delete together, and a database that is not human-readable.

## Discussion (Context)

ADR-0008 (Proposed, #69) stores metric contributions as monthly JSON-lines files because the queries of #70, #72 and #77 are small grouped sums and no new package is needed. It says it is revisited if the data outgrows it, and that moving a contribution to another month "needs an atomic recovery protocol before it is supported". The epic (#247) changes what must be stored, not mainly how much:

- per-prompt records (context size, timing, flags) next to per-session contributions;
- mutable data the user enters: effort ratings, findings during a session, end-of-session reports, recommendation states and the date they were applied, consents, dismissed items, disk warning thresholds;
- derived records that refer to each other: classification labels per prompt, layered reports built on lower-level reports, effect measurements that link a recommendation to a before and after period;
- machine records for #349: disk scan results, alert incidents with snooze state, and an audit log of cleanup actions.

What exists today (read from the repository, not assumed): the data root is `%LOCALAPPDATA%\SessionInsights`, resolved by `SessionInsightsOptions.ResolveDataRoot()`. `ExcludedSessionsStore.cs` and `TerminalSettingsStore.cs` keep small JSON files and write them in place with `WriteAllText`; `ReportCoordinator.cs` writes its report run files the same way; `TokenStore.cs` writes the token under a user-only ACL. No store writes atomically yet, and no package for a database is in `Directory.Packages.props`. The README says the uninstaller removes all data under the data root.

Hard rules that bind every option (ADR-0017): full GDPR (AVG) compliance and own sessions only. In practice: data minimisation, purpose limitation, a lawful basis, storage limitation, transparency, and the rights to access, deletion and portability for every record kind. #354 adds that transcripts and text the user types can hold secrets.

Criteria: crash safety, transactional updates across related records, schema evolution, the query needs of the epic (group by prompt, session, repository, week, task type and later harness version), size after one year, backup and uninstall behaviour, inspectability, and package approval.

Non-goals: this ADR implements nothing (#69 and #252 do), adds no package, and gives no legal opinion: the lawful basis below is the owner's choice and no privacy review or legal check was done.

### Storage options

#### 1. Keep ADR-0008 for metric contributions and add small JSON stores for the rest

- Crash safety: workable if every store adopts temp-and-replace, which is new code in each store. Several files can never be updated together, so a change that touches a recommendation state and an effect measurement can be torn between files.
- Related records: references between records are checked by hand, in memory.
- Schema evolution: a version field per file and hand-written migration code per file.
- Queries: load and group in memory. Fine for contributions; awkward for layered reports and effect measurements that join several kinds.
- Size, backup, uninstall: plain files under the data root, easy to copy, removed with the data root.
- Inspectability: best.
- Package: none.
- Lost because the epic's derived records are exactly the case ADR-0008 did not have: related, mutable records need atomic multi-record updates, and rebuilding that out of JSON files means writing a small database by hand.

#### 2. One SQLite database through `Microsoft.Data.Sqlite`, superseding ADR-0008

- Crash safety: WAL mode and transactions; a kill mid-write leaves the last committed state.
- Related records: foreign keys and transactions.
- Schema evolution: versioned migrations run in a transaction.
- Queries: SQL for all the epic's groupings.
- Size, backup, uninstall: one database plus its `-wal` and `-shm` files, to be copied and removed together; removed with the data root.
- Inspectability: not human-readable without a tool; a corrupt file is opaque to repair by hand.
- Package: `Microsoft.Data.Sqlite` and its native asset, which the owner approved for this design on 2026-12-11 (added only in #252) and which enlarges the self-contained `win-x64` publish (the size is unmeasured, > TODO: confirm).
- Lost because it rewrites a decision for data that has no problem: immutable, re-derivable metric contributions fit append-friendly files, can be back-filled and discarded without touching user-entered data, and a corrupt month there costs one month of re-derivable data, whereas a corrupt single database would also hold what the user typed.

#### 3. Hybrid: SQLite for user-entered, derived and machine data, JSON-lines for metric contributions

- Takes the transactional and migration properties where the epic needs them and keeps ADR-0008 where it already fits.
- Costs the package of option 2 (plus the DPAPI package of the privacy decision) and two stores to explain, back up and delete together.
- Chosen. See the decision.

#### Where a record lives when it fits both

Per-prompt records are immutable measurements read from transcripts (context size, timing, flags), re-derivable while the transcript exists, and keyed by source identity. They are stored like metric contributions, in the JSON-lines files, as a separate kind with its own identity and its own retention, not in the database. Derived records that refer to them hold the prompt's identity, not a foreign key; that reference is checked in code, and a derived record whose source row is gone is rebuilt or dropped, never kept as an orphan.

### Privacy options

Each question below has options considered and the reason the others lost.

- **Repository display names after transcripts are pruned.** (a) A local map from repository hash to display name, kept in the database with consent. (b) Names are lost with the transcripts and pages show the hash. (c) Names derived live only while the source exists. (b) and (c) lost because a trend page that shows an opaque hash for last quarter's work is not usable, and (a) can be switched off and deleted. A repository name can still be personal or confidential (a customer name), hence consent and deletion.
- **Repository-relative file paths and the file and folder names on the This machine page.** (a) Stored with consent. (b) Never stored, shown only while the source exists. (c) Stored always. (c) lost on minimisation. (a) alone lost because the default must not keep names. The choice is (b) by default and (a) when the user gives a separate consent; absolute paths are never stored in either case.
- **Free text the user writes (findings, end-of-session reports).** (a) Stored as is in the database, with the file access the data root inherits from the user's profile folder (only the token file gets a user-only ACL today, in `TokenStore.cs`). (b) Encrypted per field with DPAPI, current-user scope. (c) Not stored, shown once. (c) lost because the epic's purpose is to keep them. (a) lost because the file is readable by anything that runs as the user and by any copy of the file, including a backup taken to another machine, and the text can hold secrets or customer information (#354). (b) is chosen. DPAPI does not stop other processes of the same Windows user, and an encrypted field cannot be searched in SQL; both are accepted.
- **Retention and "delete my data".** (a) Keep everything forever, as ADR-0008 does for metrics. (b) A stated retention per kind plus a Settings action per kind and for all. (a) lost for everything except the metric contribution rows ADR-0008 already covers (their keep-forever default stays), because storage limitation applies to the new kinds, which are more granular.

## Solution (Decision)

**Relation to ADR-0008: this ADR amends it, it does not supersede it.** ADR-0008 stays Proposed and keeps deciding the metric contribution files. A short amendment is appended to ADR-0008 in the same pull request, pointing here. #69 stays as it is; #252 implements the record kinds below.

What we will do:

1. **Two stores in the data root.** `snapshots/YYYY-MM.jsonl` as in ADR-0008, plus `insights.db`, a SQLite database accessed through `Microsoft.Data.Sqlite`, opened with WAL mode, with every multi-record change in one transaction.
2. **Versioned migrations.** The database carries a schema version (`PRAGMA user_version`); ordered migrations run in a transaction on start. The JSON-lines rows keep ADR-0008's `schemaVersion`. A database with a newer version than the app knows is opened read-only and reported, never altered.
3. **Corruption.** The database is checked on start. A database that fails the check is renamed aside (not deleted) and reported in the app, so the user can delete it or send it for repair; the app does not silently start a new empty one over it.
4. **Record kinds.**

| Kind | Store | Identity | Mutability | Retention (the owner's decision of 2026-12-11; the user cannot change the numbers) |
|---|---|---|---|---|
| Metric contribution (ADR-0008) | JSON-lines | source, session id, contribution id | revised only as ADR-0008 says | keep until cleared (ADR-0008) |
| Per-prompt (stored like contributions, a separate kind) | JSON-lines | source, session id, prompt id (source-provided) | immutable; revised only by a trustworthy re-read | 12 months, then removed; the metric contribution rows stay until cleared. This time-based removal and the per-kind delete are changes to ADR-0008, recorded in its amendment |
| Per-session | JSON-lines | source, session id | derived from contributions at read time | follows the contributions |
| Repository | database | salted repository hash (the ADR-0008 salt) | display name editable and removable | until the user removes it or withdraws the consent; a repository with no record left in any kind is removed |
| User-entered (ratings, findings, reports, recommendation states, dismissed items, thresholds) | database | generated opaque id | mutable | until the user deletes it; free text encrypted per field |
| Consent | database | consent kind | mutable; keeps the date given and withdrawn | until the user deletes all data in Settings (that removes the database that holds it, so the app asks again) or the data root is deleted; withdrawing a consent deletes what it covered |
| Derived (classification labels, layered reports, effect measurements) | database | opaque id plus the identities of the records it derives from | rebuilt when its sources change | removed with its sources; never outlives them |
| Machine: disk scan results | database | scan id | replaced by the next scan | latest scan only. Without the file-and-folder consent: sizes, counts and category totals, no names. With it: names too |
| Machine: alert incidents and snooze state | database | incident id | snooze mutable | 90 days after the incident ends. Holds the alert kind, times, the measured value, the threshold and the snooze state; never file or folder names |
| Machine: cleanup audit log | database | entry id | not edited by the app; changed only by the user's Settings delete, by withdrawing the file-and-folder consent (which clears the names in its entries, not the entries) and by retention | 12 months. Without the consent: action kind, time, item count, bytes freed and outcome, no names. With it: names too |

5. **Back-fill of per-prompt records**, on first run and whenever the transcripts change: the same rule as ADR-0008. Identity is the source's own stable prompt id; never a line offset, mutable attribution or a hash of prompt text. Only transcripts still present are read; a prompt whose identity or completeness cannot be established is not back-filled and the coverage limit is shown, not hidden. Back-fill is idempotent: a re-run after a crash adds nothing twice. It never reads or overwrites user-entered records. After a back-fill, derived records are rebuilt from their sources.
6. **Privacy, by kind.**
   - Repository names and file or folder names are stored only after a consent the user gives in the app, one consent per kind (repository names; file and folder names). The consent is opt-in and **off by default**: the owner decided on 2026-12-11 that this holds "for now", so the default can change only through a new decision (an ADR that supersedes or amends this one). Without consent only the hash is stored and file names are shown while the source exists. Withdrawing a consent deletes what it covered.
   - Free text is stored only after a third consent, for free text, given in the app (opt-in, off by default, the same rules). It is encrypted per field with DPAPI, `DataProtectionScope.CurrentUser` (the owner's decision of 2026-12-11). Microsoft Learn: only threads running under the current user context can unprotect `CurrentUser` data; DPAPI keeps its key data in the user profile, so unprotecting fails when the profile is not available; and decryption usually can be done only on the computer where the data was encrypted (`DpapiDataProtector` documentation, .NET Framework). The owner was told the consequence, which holds here: encrypted values are bound to the user and the machine, so a copy of `insights.db` cannot be moved to another machine or user, and a profile or account reset can make the encrypted fields unreadable. Export therefore decrypts them (the user gets readable JSON). Whether the app offers a backup, and how it treats the encrypted fields, stays open (see Follow-ups). The app never copies text from a transcript or a prompt into a free-text field. The entry form says that the text is kept, says how to delete it, and warns against putting secrets, customer information or other people's personal data in it (#354). Whether that warning is enough for third-party or customer data typed into free text is **not settled**.
   - Settings gets, per record kind and for all kinds together, **delete** (removes the database rows and the JSON-lines rows of that kind) and **export** (the user's own records as readable JSON, for access and portability, since the database itself is not human-readable). SQLite keeps deleted content in the file unless `secure_delete` is on (normally off, per sqlite.org; `FAST` overwrites b-tree pages but can leave traces on freelist pages), and consented names are not encrypted. So every delete and every retention purge sets `PRAGMA secure_delete=ON` for its connection, then runs a WAL checkpoint (truncate) and, for a delete of a whole kind, `VACUUM`. > TODO: confirm with a test in #252 that a deleted name cannot be found in `insights.db` or its `-wal`, and that the cost of `VACUUM` is acceptable. Deleting everything removes `snapshots/`, `insights.db` with its `-wal` and `-shm` files, and the salt. The uninstaller still removes the whole data root.
   - Retention in the table is enforced by a purge at start-up and once a day while the server runs; the purge is itself written to no log that holds record content.
7. **Never stored (updates the list in ADR-0008).** Still never: prompt or response text, tool arguments or tool output, file contents, session recaps, message content, usernames, machine identifiers, git remote URLs, absolute file paths, and Claude or Copilot credentials or balances. Changed: repository display names and repository-relative or machine file and folder names may be stored, only after the matching consent above, and the text the user writes in the app is stored encrypted as the one kind of free text. ADR-0008's rule against project names and file paths is replaced by this consent rule for the data it covers.
8. **ADR-0017.** Only the running user's own session data is read, derived and stored; no kind holds another person's data, and nothing leaves the machine. **Lawful basis (Art. 6(1) GDPR), the owner's decision of 2026-12-11.** The owner has no privacy officer or other privacy reviewer and chose: consent (Art. 6(1)(a)) for everything optional, that is repository names, file and folder names and free text, and legitimate interest (Art. 6(1)(f)) for the core metrics (the metric contributions, per-prompt and per-session records and the records derived from them). **No privacy review or legal check was done.** This is the owner's answer on scope; it settles scope, never GDPR compliance (AGENTS.md hard rule), and nothing here is a legal opinion. Who the controller is has not been assessed. Draft legitimate-interest assessment for the core metrics, written by the author of this ADR for the owner to confirm (> TODO: confirm):
   - Interest: the user sees trends in their own AI-assisted work, which the CLIs' own transcript retention cannot give them.
   - Necessity: the stored values are counts, token and cost figures, timings and hashed identifiers, the minimum the trend queries need; no prompt or response text is stored; the alternative of storing nothing leaves no history once transcripts are pruned.
   - Effect on the person: the data describes only the user's own sessions, stays on the user's machine, and is not sent anywhere or shown to anyone else.
   - Safeguards: the "never stored" list, a retention per kind, delete and export per kind, a salted hash instead of project names, and own sessions only (ADR-0017).

   Free text the user writes can name third parties or hold customer information (the case ADR-0017 names). The consent of the user does not cover those people, and how that is handled is **not settled**; the ADR keeps the entry-form warning and the rule that the app never copies transcript text, and nothing more. Data minimisation is the default of the "never stored" list, purpose limitation is the per-kind table, storage limitation is the retention column, transparency is the Settings view of what each kind holds, and access, deletion and portability are the export and delete actions.

What we will not do:

- Add either package in this pull request. The owner approved both for this design on 2026-12-11 (`Microsoft.Data.Sqlite` with `SQLitePCLRaw.bundle_e_sqlite3`, and `System.Security.Cryptography.ProtectedData`); the approval is for the design, not for an implementation, and #252 adds them. Fallback if an approval is later withdrawn: without `Microsoft.Data.Sqlite` this ADR falls back to option 1 with a temp-and-replace write for every JSON store, and the multi-record updates of the epic need a new decision; without `System.Security.Cryptography.ProtectedData` the store is unaffected and free text is not stored until the owner chooses between storing it unencrypted (privacy option (a)) and not keeping it.
- Store user-entered or derived data in the JSON-lines files, or per-prompt data in the database.
- Move a record between months; ADR-0008's open item on a cross-month recovery protocol stays open and is not decided here.
- Store anything on the "never stored" list, or read any other person's data.

## Consequences (Results)

Positive:

- Related, mutable records change atomically and migrate by version; a kill mid-write leaves the last committed state.
- ADR-0008's decision for metric contributions (immutable, re-derivable rows, readable files, corruption confined to a month) is kept; only the retention and delete behaviour of the month files changes, as the amendment to ADR-0008 records.
- Every record kind has an identity, mutability, retention and a delete and export action, so the GDPR rights are testable per kind.
- Names and free text, the likeliest personal or confidential data, are optional, consented or encrypted, and deletable.

Negative:

- Two new packages: `Microsoft.Data.Sqlite`, which brings the `SQLitePCLRaw.bundle_e_sqlite3` native bundle by default (Microsoft Learn, "Custom SQLite versions"), and `System.Security.Cryptography.ProtectedData` (Microsoft Learn, "How to use data protection": on .NET the sample needs that NuGet package). Both ship in the self-contained `win-x64` publish. The owner approved both for this design on 2026-12-11; #252 adds them.
- Two stores to keep consistent and to delete together; derived records reference per-prompt rows by identity, not by a foreign key.
- The database is not human-readable and its `-wal` and `-shm` files must travel with it. The export action is the inspectability substitute.
- DPAPI encryption (`CurrentUser`) ties free text to the Windows user and the machine: a file copy cannot be moved to another machine or user, a profile or account reset can make the encrypted fields unreadable, and they are not searchable. Export decrypts. Backup is not decided: > TODO: confirm whether the app offers a backup, and how it treats the encrypted fields.
- DPAPI needs the `System.Security.Cryptography.ProtectedData` package: Microsoft Learn shows it as required on .NET, and the backend projects reference only `Microsoft.AspNetCore.App`. The `Microsoft.WindowsDesktop.App` framework is not referenced. Checked on origin/main (2026-12-11): neither `Microsoft.Data.Sqlite` nor `ProtectedData` appears in any `.csproj`, `.props` or `packages.lock.json`, so both are new.

Follow-ups:

- Decided by the owner on 2026-12-11 and recorded above (the owner's answers in the session, not verified facts or legal conclusions): approval of both packages for this design, DPAPI `CurrentUser` encryption of free text, the retention numbers, and consent opt-in with default off (for now). The lawful basis is chosen by the owner (consent for the optional data, legitimate interest for the core metrics); reliance on legitimate interest is pending follow-up (1) below. Not decided by anyone with privacy expertise: no privacy review or legal check was done.
- Still open: (1) confirm the draft legitimate-interest assessment, and who the controller is. Owner: the repository owner. Trigger: before #252 stores any core-metric record. (2) Third-party or customer data typed into free text. Owner: the repository owner. Trigger: before #252 builds the free-text entry. (3) Whether the app offers a backup and how it treats encrypted fields. Owner: the repository owner. Trigger: before #252 builds export or backup. (4) ADR-0008's open items, salt recoverability and moves across months. Owner: the repository owner. Trigger: before #69 or #252 starts. (5) A test in #252 that a deleted name cannot be found in `insights.db` or its `-wal` after `secure_delete`, a checkpoint and `VACUUM`, and that the `VACUUM` cost is acceptable. Owner: whoever implements #252. Trigger: the delete feature.
- Measure the `win-x64` publish size with both packages and the data size after a representative year. Owner: whoever implements #252. Trigger: first draft of #252.
- Revisit this ADR if a shared or multi-user deployment is ever wanted; ADR-0017 rules it out until a new ADR says otherwise.

## Amendment 2026-12-19: consent is the lawful basis of the usage-history metrics (#543)

These are the owner's decisions of 2026-12-19, made in the session (#543). They are not legal conclusions. No human privacy review has taken place, and nothing here claims that the basis is sufficient. The original text, status and decisions above stay as they are. This amendment replaces item 8's legitimate-interest basis for the metric contributions with consent, records consent as the basis of the other kinds of data of decision 11, and says where it changes follow-ups (1) and (4).

**Why.** Item 8 chose legitimate interest (Art. 6(1)(f) GDPR) for the core metrics and left the assessment unconfirmed (follow-up 1). The owner decided to use consent (Art. 6(1)(a)) for the usage-history metrics instead, so that the writer of #69 does not rest on an unconfirmed assessment. #69 must not start its writer before this amendment is merged.

### Decisions

1. **Consent "keep usage history" (`usage-history`).** One in-app consent, opt-in, default off, asked at first start. It covers the metric contributions defined in `docs/metrics.md`, section "Usage metrics over time". It replaces item 8's legitimate-interest basis for those, with no fallback to another basis after withdrawal. No metric contribution is stored without it. Withdrawing stops writing and deletes what the consent covered. Back-fill reads old transcripts only after consent is given. The app is fully usable when the consent is declined.
2. **Per-prompt, per-session and derived records.** The `usage-history` consent does not cover them. They stay not stored unless a kind in the consent catalogue (decision 11) covers them: `prompt-records` covers per-prompt records, and no kind covers per-session or derived records, which are not stored until a later amendment gives them a lawful basis. Item 8's legitimate-interest basis is not relied on for any of them. The new kinds of decision 11 get their basis here, but nothing of them is stored until a later issue gives the storage design and the purpose (the store is #252, the metric definitions are #251). Retention is in decision 11.
3. **Consent "keep names of agents, skills and plugins" (`agent-names`).** A separate in-app consent, opt-in, default off, with no allowlist. It is carved out of the never-stored list's "tool arguments" in item 7. Withdrawing it deletes the names. Names are back-filled from transcripts that still exist after the consent is given. Without it only counts are stored. It is the only consent that depends on another: withdrawing `usage-history` also withdraws it and deletes the names (decision 5).
4. **Consent texts.** Each text says, as far as it is true for its kind: the data stays on the user's computer, in their own user folder; your usage history is not sent anywhere and not shared, and there is no online storage for it (the app has an update check, so the text does not say that the app never connects); the figures are about their own sessions only (for `effort-ratings`, their own entries), never prompts, answers, file contents or paths; it can be switched off and deleted in one action. Declining has equal prominence, there is no nagging, and nothing is on by default. Every claim must be true and testable, for example through a check that the store and its writer make no network call. A text does not claim that the metric files are encrypted: they are plain, readable JSON-lines, and only free text the user writes is encrypted (this ADR, privacy options). Encryption of the metric files is not decided and is not part of #69.
5. **Where the consent record lives (an accepted deviation from item 4).** The record table of item 4 puts the consent kind in `insights.db`. For the first release the owner explicitly accepts a separate `consents.json` in the data root instead. `settings.json` is not used, because its store rewrites the whole file. #252 may move the record into its database later. The rules of the record:
   - Per consent kind it keeps `givenAt`, `withdrawnAt` and `textVersion`. This is the date given and the date withdrawn that item 4 already asks for. The ADR-0008 amendment of #544 adds the fields for the Clear watermark.
   - Every `textVersion` has an immutable text. The record is keyed by the consent kind names of decision 11.
   - A missing or unreadable `consents.json` means no consent: writing stops, nothing is deleted, and the app asks again, naming the folder, the months and the size of what is stored. If the user declines in that re-ask, writing stays paused and the stored data is kept; nothing is deleted automatically. Deleting stays the user's own choice, through Clear or withdraw in Settings. Keeping data while no consent record can be shown is an item for the AI-assisted privacy review below (Art. 7(1) GDPR).
   - Withdrawing the history consent also withdraws the names consent (`agent-names`). After a re-grant, the names consent shows as "not asked", never "declined".
6. **A change to a consent text.** The app shows the new text, asks again, and stores the new consent with the new `textVersion`. While the question is unanswered, writing pauses. Data already stored stays. If the user declines the new text, writing stays paused and nothing is deleted automatically. Deleting stays the user's own separate choice, through Clear or withdraw in Settings. This holds for each consent kind, with its own `textVersion`: a text change needs a new version and asks again for that kind only.
7. **Re-grant of `usage-history` after a withdrawal, and after a lost consents file.** A grant of `usage-history` after a withdrawal of `usage-history` resets the Clear watermark and back-fills everything still on disk; there is no separate rebuild action. This is the owner's decision of 2026-12-19. The owner also decided on 2026-12-19 that a grant of `usage-history` after a lost or unreadable `consents.json`, with no withdrawal of `usage-history` in between, does not reset the Clear watermark: the copy in `snapshots/cleared.json` stays in force, so what the user cleared stays cleared, because a lost file is not a choice by the user to bring history back. **Salt (the owner's decision of 2026-12-19):** a Clear does not delete the salt and creates no new salt; only a withdrawal of `usage-history` deletes the salt. A new salt is created at the first grant of `usage-history` and at a grant of `usage-history` after its withdrawal, not after a lost `consents.json`, since otherwise every project's history would split while the data is kept. What happens when the salt file itself is lost or unreadable is not decided. > TODO: confirm. The ADR-0008 amendment of #544 carries the mechanics and states the same rule. A names grant after a Clear is stated there too (it never brings back names from before the Clear) and is not decided here. Whether a new text version that is granted after a Clear brings back anything from before the Clear is not decided. > TODO: confirm. These are the owner's decisions, not legal conclusions.
8. **Export, for item 6 of the decision.** Item 6 requires export per record kind, and with consent as the basis the right to data portability applies. The owner decided on a minimal export: it writes the user's own records as one plain, readable JSON file, saved by the user in a folder of their choice. The app has no import action, nothing is sent anywhere, and the screen says that a saved file is a copy the app cannot protect. A file protected with DPAPI was considered and not chosen: it needs the `System.Security.Cryptography.ProtectedData` package, which the owner approved only for free text in this ADR; it is not readable in a plain editor; and it weakens portability.
9. **Data root.** When the data root is configured elsewhere than the default user folder, the consent texts say "in the folder you configured", and the app warns when the folder looks synchronised. The record folder and `consents.json` get a user-only access list, as the token file has (GDPR Art. 32).
10. **Order of work.** This amendment must be merged before the writer step of #69 starts. The steps before it (measurement, the ADR-0008 amendment of #544, the month-file store and extraction) write nothing and may go earlier. Copilot data is part of the first release.
11. **Consent catalogue (the owner's instruction of 2026-12-19, extending the scope of #543).** Each kind below is its own consent, opt-in, default off, separately withdrawable, and withdrawing one deletes only that kind (item 6 of the decision already says that withdrawing a consent deletes what it covered, and gives delete and export per record kind), except that withdrawing `usage-history` also withdraws `agent-names`. Each has a stable kind name, used as its identifier in `consents.json`, and its own `textVersion`. The lawful basis of every kind is consent (Art. 6(1)(a) GDPR), the owner's choice, with no legitimate-interest fallback; no human privacy review has taken place. This amendment defines no metric (that is #251) and no screen (that is #369 and #373): it records only the consents, their names and the requirements for their texts.
   - `usage-history`: session-level usage history, decisions 1 and 4 to 8.
   - `agent-names`: names of agents, skills and plugins, decision 3. It depends on `usage-history`.
   - `prompt-records`: per-prompt records, for example context size per prompt and user reply time per prompt. It stands alone.
   - `effort-ratings`: effort ratings that the user enters themselves, a user-entered data source. It stands alone.
   - `build-test-outcomes`: build and test outcomes per command category. Only a category from a fixed allowlist is stored, never command text, which this ADR treats as tool arguments and never stores. The owner chose it as its own consent. It stands alone.

   **Nothing of `prompt-records`, `effort-ratings` and `build-test-outcomes` is stored** until a later issue gives the storage design and the purpose (the store is #252, the metric definitions are #251). Retention: `prompt-records` follows the per-prompt row of the record table in item 4 of the decision ("12 months, then removed; the metric contribution rows stay until cleared"), and `effort-ratings` follows its user-entered row ("until the user deletes it; free text encrypted per field"), unless a later amendment changes them. `build-test-outcomes` has no retention in item 4 yet. > TODO: confirm. Delete and export per record kind come from item 6 of the decision; the exact delete behaviour of each new kind is decided with its storage design. > TODO: confirm

   **What the text of every consent explains, in plain language, for all five kinds:** (1) what the permission covers: which data, at what granularity, kept where (locally; from the user's own transcripts only, or, for `effort-ratings`, as the user entered them); (2) what it is used for: which metrics or pages depend on it; (3) the consequence of granting it and the consequence of not granting it, for example that without it a page shows no figures of that kind. The word is "consequence". The text of `usage-history` also says what happens to the names when the history consent is withdrawn: the `agent-names` consent is withdrawn too and the names are deleted. The wording of each text, and the pages that depend on each kind, are not decided here. > TODO: confirm. Decision 4 holds for every kind: each claim is true and testable, "your usage history is not sent anywhere" is used only for what is true, and no text claims that the metric files are encrypted. A text change needs a new `textVersion` and asks again for that kind (decision 6).

### Follow-ups of the original decision

- **Follow-up (1)**, the legitimate-interest assessment, is superseded for the metric contributions, because consent is now their basis. Who the controller is stays open (see below).
- **Follow-up (4)**, salt recoverability, is decided by the owner and recorded in the ADR-0008 amendment of #544, not here: the salt is not recoverable, and a `saltId` per record shows a break in history.

### Open points

- Who the controller is. > TODO: confirm
- Whether consent is sufficient as the basis for these metrics and for the other kinds of decision 11. It is not settled for any of them. > TODO: confirm
- Consent record keeping: `givenAt`, `withdrawnAt` and `textVersion` are decided above (decision 5). Whether they are enough to show consent, including for data kept while no record can be shown (Art. 7(1) GDPR). > TODO: confirm
- Retention of `consents.json`, and whether Delete all in Settings removes it. > TODO: confirm
- One withdrawal reaching another kind: item 4 stores per-prompt records in the `snapshots/` month files, the ADR-0008 amendment of #544 has a withdrawal of `usage-history` delete the whole `snapshots/` folder, and item 4's Repository row removes a repository with no record left in any kind, while decision 11 says `prompt-records` stands alone and a withdrawal deletes only its own kind. How these fit together is not decided here. > TODO: confirm

### Compliance gate: an AI-assisted privacy review

Before the pull request of the first release of #69 (the one that lets users give consent) is merged, the open points "who is the controller" and "is consent sufficient" must be examined by an AI specialist that the owner sets up, and the examination covers the texts of every consent kind of decision 11. The owner arranges the specialist. That examination is an **AI-assisted review and is NOT a review by a privacy officer or a lawyer.** This amendment and that pull request must say so visibly, and must not claim that the basis is sufficient. Until the outcome is recorded, both points stay marked `> TODO: confirm`.

### Consequences of the amendment

- The metric contributions are stored only for a user who gave the history consent. Without it the app stores no usage history and works fully; it still keeps data such as its settings, the token and `consents.json`.
- Per-session and derived records are not stored until a later amendment gives them a lawful basis. Item 8's legitimate-interest basis is not relied on for them, and follow-up (1) stays open for them. Per-prompt records are stored only under `prompt-records`, once its storage is designed. This narrows what #69 may write in the first release.
- The kinds `prompt-records`, `effort-ratings` and `build-test-outcomes` have a basis but no storage: nothing of them is stored. Owner: the repository owner. Trigger: a later issue gives the storage design and purpose (the store is #252, the metric definitions are #251); #369 and #373 give the screens. `build-test-outcomes` also needs a retention.
- Every consent text carries the three explanations of decision 11 and has its own `textVersion`. Owner: > TODO: confirm. Trigger: each consent screen.
- The consent texts become requirements with checks, among them no network call by the store and its writer, and no claim that the metric files are encrypted. Owner: whoever implements #69. Trigger: the consent screens.
- `consents.json` is a second place for state beside `insights.db`. Owner: whoever implements #252. Trigger: #252 may move the record into the database.
- An exported file is a copy that the app cannot protect, and there is no import. Owner: > TODO: confirm (#69 or #252). Trigger: the export screen.
- The two open points stay open until the AI-assisted review is recorded, and that review is not a legal opinion. Owner: the repository owner. Trigger: before the first-release pull request of #69 is merged.
