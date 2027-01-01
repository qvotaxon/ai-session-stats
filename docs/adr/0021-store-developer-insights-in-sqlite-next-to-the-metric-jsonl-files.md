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
   - Per consent kind it keeps `givenAt`, `withdrawnAt` and `textVersion`. This is the date given and the date withdrawn that item 4 already asks for. The ADR-0008 amendment of #544 adds the Clear time to the `usage-history` entry.
   - Every `textVersion` has an immutable text. The record is keyed by the consent kind names of decision 11.
   - A missing or unreadable `consents.json` means no consent: writing stops, nothing is deleted, and the app asks again, naming the folder, the months and the size of what is stored. If the user declines in that re-ask, writing stays paused and the stored data is kept; nothing is deleted automatically. Deleting stays the user's own choice, through Clear or withdraw in Settings. Keeping data while no consent record can be shown is an item for the AI-assisted privacy review below (Art. 7(1) GDPR).
   - Withdrawing the history consent also withdraws the names consent (`agent-names`). After a grant of `usage-history` following its withdrawal, `agent-names` shows as "not asked", never "declined".
6. **A change to a consent text.** The app shows the new text, asks again, and stores the new consent with the new `textVersion`. While the question is unanswered, writing of that kind pauses. Data already stored stays. If the user declines the new text, writing stays paused for that kind and nothing is deleted automatically. Deleting stays the user's own separate choice, through Clear or withdraw in Settings. This holds for each consent kind, with its own `textVersion`: a text change needs a new version and asks again for that kind only.
7. **Re-grant of `usage-history` after a withdrawal, and after a lost consents file.** A grant of `usage-history` after a withdrawal of `usage-history` resets the Clear watermark and back-fills everything still on disk; there is no separate rebuild action. This is the owner's decision of 2026-12-19. The owner also decided on 2026-12-19 that a grant of `usage-history` after a lost or unreadable `consents.json`, with no withdrawal of `usage-history` in between, does not reset the Clear watermark: the copy in `snapshots/cleared.json` stays in force, so what the user cleared stays cleared, because a lost file is not a choice by the user to bring history back. **Salt (the owner's decision of 2026-12-19):** a Clear does not delete the salt and creates no new salt; a withdrawal of `usage-history` deletes it, and Delete all in Settings still removes it (item 6 of the decision: "Deleting everything removes `snapshots/`, `insights.db` with its `-wal` and `-shm` files, and the salt"). A new salt is created at the first grant of `usage-history` and at a grant of `usage-history` after its withdrawal, not after a lost `consents.json`, since otherwise every project's history would split while the data is kept. What happens when the salt file itself is lost or unreadable is not decided. > TODO: confirm. The ADR-0008 amendment of #544 carries the mechanics and states the same rule. A grant of `agent-names` after a Clear is stated there too (while that Clear's watermark is in force it never brings back names from before the Clear) and is not decided here. Whether a new `usage-history` text version that is granted after a Clear brings back anything from before the Clear is not decided. > TODO: confirm. These are the owner's decisions, not legal conclusions.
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
- One withdrawal reaching another kind: item 4 stores per-prompt records in the `snapshots/` month files, the ADR-0008 amendment of #544 has a withdrawal of `usage-history` delete the month rows, the month index, the name files, both copies of the Clear watermark and the salt, without touching the data of other consent kinds (it withdraws `agent-names` too and deletes the names), and leaves open where the delete of one kind stops in the shared month files, and item 4's Repository row removes a repository with no record left in any kind, while per-prompt rows would share those month files, decision 11 says `prompt-records` stands alone and a withdrawal deletes only its own kind. How these fit together is not decided here. > TODO: confirm

### Compliance gate: an AI-assisted privacy review

Before the pull request of the first release of #69 (the one that lets users give consent) is merged, the open points "who is the controller" and "is consent sufficient" must be examined by an AI specialist that the owner sets up, and the examination covers the consent texts that the first release asks for (`usage-history` and `agent-names`). The owner arranges the specialist. The text of each later kind of decision 11 gets the same AI-assisted examination before its consent screen ships. > TODO: confirm. That examination is an **AI-assisted review and is NOT a review by a privacy officer or a lawyer.** This amendment and that pull request must say so visibly, and must not claim that the basis is sufficient. Until the outcome is recorded, both points stay marked `> TODO: confirm`.

### Consequences of the amendment

- The metric contributions are stored only for a user who gave the history consent. Without it the app stores no usage history and works fully; it still keeps data such as its settings, the token and `consents.json`.
- Per-session and derived records are not stored until a later amendment gives them a lawful basis. Item 8's legitimate-interest basis is not relied on for them, and follow-up (1) stays open for them. Per-prompt records are stored only under `prompt-records`, once its storage is designed. This narrows what #69 may write in the first release.
- The kinds `prompt-records`, `effort-ratings` and `build-test-outcomes` have a basis but no storage: nothing of them is stored. Owner: the repository owner. Trigger: a later issue gives the storage design and purpose (the store is #252, the metric definitions are #251); #369 and #373 give the screens. `build-test-outcomes` also needs a retention.
- Every consent text carries the three explanations of decision 11 and has its own `textVersion`. Owner: > TODO: confirm. Trigger: each consent screen.
- The consent texts become requirements with checks, among them no network call by the store and its writer, and no claim that the metric files are encrypted. Owner: whoever implements #69. Trigger: the consent screens.
- `consents.json` is a second place for state beside `insights.db`. Owner: whoever implements #252. Trigger: #252 may move the record into the database.
- An exported file is a copy that the app cannot protect, and there is no import. Owner: > TODO: confirm (#69 or #252). Trigger: the export screen.
- The two open points stay open until the AI-assisted review is recorded, and that review is not a legal opinion. Owner: the repository owner. Trigger: before the first-release pull request of #69 is merged.

## Amendment 2026-12-20: the consent record keeps an answer list per kind (#562)

This amendment changes the form of decision 5 of the amendment of 2026-12-19 (#543), "Per consent kind it keeps `givenAt`, `withdrawnAt` and `textVersion`", answers for #69 the open point "Retention of `consents.json`, and whether Delete all in Settings removes it" as far as #69 goes, and records the owner's answers of 2026-12-20 on the two open points of decision 7: "What happens when the salt file itself is lost or unreadable is not decided" (writing pauses, nothing is deleted, and the user can start a new project key, with a labelled break per project) and "Whether a new `usage-history` text version that is granted after a Clear brings back anything from before the Clear is not decided" (it brings back nothing). `consents.json` holds, per consent kind name, an append-only list of answers (`give`, `decline` or `withdraw`, each with its `textVersion` and its time in UTC); for `usage-history` it also holds the Clear time as `clearedAt`. `givenAt`, `withdrawnAt` and `textVersion` are the latest give, the latest withdrawal and the text version of the latest give, so they are kept as decision 5 asks, earlier dates are not overwritten, and a decline is recorded. A kind with no answer is "not asked"; `agent-names` is also "not asked" when it has no answer after the latest withdrawal of `usage-history`. The application writes only the kinds it asks for and keeps the entries of other kinds unchanged. In #69 the application never deletes `consents.json` (the owner's decision of 2026-12-20). The uninstaller removes the default data folder, and with it `consents.json`; a data root that the user configured (decision 9) is not removed by the uninstaller, so `consents.json` stays there until the user deletes it. > TODO: confirm (the configured-root case). Whether a later Delete all removes it is decided with that issue's design. > TODO: confirm. Whether this record is enough to show consent (Art. 7(1) GDPR) stays an open point for the AI-assisted privacy review. > TODO: confirm. Who the controller is stays open as well. > TODO: confirm. Where the amendment of 2026-12-19 and this one differ, this one decides; the older text is not rewritten. The decisions marked as the owner's are choices on scope, not legal conclusions.

## Amendment 2026-12-20: controller position and the owner's decisions on the AI-assisted privacy review (#596)

This amendment records the owner's decisions of 2026-12-20 on the AI-assisted privacy review of the usage history design, which the compliance gate of the amendment of 2026-12-19 (#543) asks for. The review is in `docs/privacy/privacy-review.md` and `docs/privacy/privacy-review-findings.md` (version 2), with an independent second review in `docs/privacy/second-review.md` (#588). **It is an AI-assisted review, not a review by a privacy officer or a lawyer.** The decisions below are the owner's choices on scope, made in a session with an AI assistant. They rest on that review and are not legal conclusions. Nothing here says that consent is a sufficient basis or that the app is compliant. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it.

### Controller position (the open point "Who the controller is")

The owner records this position. It answers the open point "Who the controller is. > TODO: confirm" of the amendment of 2026-12-19 and item 8's "Who the controller is has not been assessed", as far as a position can, without a legal determination:

1. The author of Session Insights receives none of the data, has no access to it and pursues no purpose of its own with it (the app sends no usage history anywhere; ADR-0017). The author does not act as its controller.
2. For private use, the household exemption (GDPR Art. 2(2)(c)) most likely applies.
3. For work use, the user can be the controller, or an employer or customer that directs the use (for example by deploying the app, telling staff to use it, collecting exports, or reading the files on a managed machine). The app gives them tools (local storage, export, Clear, withdraw) but takes no role in their processing.
4. Whether a person who processes only their own personal data outside a household context has GDPR duties towards themselves stays open. > TODO: confirm

So the consent texts and the docs name no controller with contact details. They say that Session Insights sends the data nowhere and that its makers do not receive it, and they point to the user guide for use at work.

### DPIA screening (F16)

The review's screening under Art. 35 is recorded: for voluntary individual use a DPIA is not indicated on that screening. An employer that uses the app to monitor staff does its own processing, which likely needs a DPIA under the list of the Autoriteit Persoonsgegevens (category 11, "Controle werknemers"); that duty is the employer's. The user guide says so (#555).

### The owner's decisions on the findings

- **F3, whose sessions the folders hold, and #511.** The four folder options (`ClaudeRoot`, `CopilotRoot`, `ClaudeConfigDir`, `CopilotHome`) are limited in code to the running user's own data (#511, option 2). Where a folder flag of #549 is still raised, the consent prompt shows the warning and asks for an unticked confirmation that the folders hold only the user's own sessions, not bundled with "Keep"; a `give` of `usage-history` is refused without it; writing pauses when a flag appears after the grant, until it is confirmed.
- **F5, the consent record.** Each answer in `consents.json` also records the text variant shown (default folder, configured folder, synchronised folder, flag with confirmation) and the surface (prompt or Settings). This extends the answer list of the amendment of #562.
- **F6, a declined new text.** After a decline of a new text version, writing pauses and the stored data stays, as decision 6 of the amendment of 2026-12-19 says. Trends stay shown in `given`, `new-text-pending` and `new-text-declined`, as the owner decided in #555. Two parts of the review's advice (Point 4) are adopted as the owner's decisions, and two are not:
  - Adopted: after a declined new text, the app shows a plain message that the earlier permission still applies, with withdraw in the same place (Art. 7(3) GDPR). This is a requirement for #549 and #555.
  - Adopted: text changes are split into editorial (no new prompt) and material (a new prompt). Who classifies a change, and how that is recorded per release, stays open. > TODO: confirm (trigger: #549 writes the texts; owner: the repository owner)
  - Not followed: the review's advice (Point 4) that after a material text change there are no trends and no writes until a new permission is given, which also covers `new-text-pending`. The owner's decision in #555 is that trends stay shown in `given`, `new-text-pending` and `new-text-declined`; writing pauses, as decision 6 of the amendment of 2026-12-19 says. It stays a named gap in the GDPR checklist of #555.
  - Not followed: the review's advice (Point 4) to offer deletion as an equal choice after a declined material change. The owner did not follow that. It stays a named gap in the GDPR checklist of #555.
- **F7 and F22, a lost record and a decline.** After a missing or unreadable `consents.json` and a decline in the re-ask, data and names stay until the user clears or withdraws, as decision 5 of the amendment of 2026-12-19 already says. The review recommended offering deletion as an equal choice; the owner did not follow that. It stays a named gap.
  The review's fallback (Point 5) is adopted, and this is recorded as the owner's answer to the open point of decision 5 of the amendment of 2026-12-19: one neutral, muted line on the Settings card, next to the existing delete actions, shown only when history is held without a consent record. Its exact wording is left to #549 and #555, inside the design system.
- **F9, a configured data root at uninstall.** The uninstaller also removes the files that Session Insights created in a data root the user configured, never the folder itself or other files in it (#597). This answers "> TODO: confirm (the configured-root case)" of the amendment of #562.
- **F12, a synchronised data root.** The consent prompt uses a text variant that says the folder is synchronised and that the sync client copies the files to its cloud; Session Insights itself sends nothing. This extends decision 9 of the amendment of 2026-12-19, which had only a warning.
- **F13, names.** No allowlist and no hashing of names (decision 3 of the amendment of 2026-12-19 stays). The `agent-names` text says that names are stored exactly as written, including the user's own custom agents and skills, and advises against names with personal or customer names, or health, religious or similar terms.
- **F14, the export.** The export includes the user's own consent answers from `consents.json` and excludes the salt. This specifies decision 8 of the amendment of 2026-12-19.
- **F20, no network.** A test proves that the store, the writer and the consent layer use no network types. It backs the text claim "your usage history is not sent anywhere" (decision 4 of the amendment of 2026-12-19).
- **F28, the salt and a Clear.** A Clear keeps the salt, as decision 7 of the amendment of 2026-12-19 says. The docs explain that rows after a Clear can be linked to copies made before it.
- **Docs (F4, F21, F23).** The README and the user guide say that the app is for the developer's own voluntary use; that on a managed machine administrators and backup tools can usually read the files, and that Clear and withdraw do not reach backups; and they contain no wording that the app is compliant or lawful.

### What stays open

- Whether consent is sufficient as the basis for these metrics and for the other kinds of decision 11 of the amendment of 2026-12-19. > TODO: confirm
- Whether the answer list is enough to show consent (Art. 7(1) GDPR), including for data kept while no record can be shown. > TODO: confirm
- One withdrawal reaching another kind (the open point of the amendment of 2026-12-19). > TODO: confirm
- The review of the final consent texts of `usage-history` and `agent-names` (finding F1). The compliance gate of the amendment of 2026-12-19 still requires it before the first-release pull request of #69 (#555) merges. Owner: the repository owner. Trigger: #549 has written the texts.

### Consequences of the amendment

- The texts, the README and the user guide can be written against a recorded position. Owner: whoever implements #549 and #555. Trigger: those pull requests.
- Not followed, and listed as named gaps in the GDPR checklist of the #555 pull request with this amendment as the decision: no trends until a new permission after a material text change (F6), and deletion offered as an equal choice (F6 after a declined material change, and F7/F22). Owner: the repository owner. Trigger: a later change of mind, or a review by a privacy officer or lawyer.
- The adopted requirements go into #549 and #555: the plain decline message with withdraw in the same place (Art. 7(3) GDPR), the split of text changes into editorial and material, and the neutral, muted Settings-card line shown only when history is held without a consent record. Owner: the repository owner. Trigger: when #549 writes the texts, and when the GDPR checklist of #555 is made.
- The position rests on an AI-assisted review. If a privacy officer or lawyer reviews the design later, their outcome replaces this position by a new amendment. Owner: the repository owner. Trigger: such a review.

## Amendment 2026-12-21: classification of consent text changes, editorial or material (#611)

This amendment records the owner's decisions of 2026-12-21 on how a change to a consent text is classified, who classifies it and how that is recorded. They answer the open point of the amendment of 2026-12-20 (#596), section "The owner's decisions on the findings", F6, second "Adopted" bullet: "Who classifies a change, and how that is recorded per release, stays open. > TODO: confirm (trigger: #549 writes the texts; owner: the repository owner)". The decisions are the owner's choices on scope, made in a session with an AI assistant. They are not legal conclusions, and nothing here says that consent is a sufficient basis or that the app is compliant. The review that the texts get is an AI-assisted review, not a review by a privacy officer or a lawyer. The owner confirmed the criteria below on 2026-12-21. The owner decided to record them as an appended amendment, which this is. The original text, status and decisions above, and the earlier amendments, stay as they are.

**What this refines.** Decision 6 of the amendment of 2026-12-19 (#543) says that a change to a consent text shows the new text, asks again and stores a new `textVersion`, and the last paragraph of decision 11 says "A text change needs a new `textVersion` and asks again for that kind (decision 6)". This amendment refines both to material changes. It does not edit them. For an editorial change, this amendment decides, as the amendment of #562 did where it differed from an earlier one.

It also refines decision 5 of the amendment of 2026-12-19 (#543), "Every `textVersion` has an immutable text": decisions 1 and 8 below scope it, so that the immutability holds per kind, version, revision and variant, and starts at the first shipped non-preview release. This is a refinement, not a reversal. Decision 5 itself is not edited.

### Criteria

The owner confirmed these criteria on 2026-12-21.

A change to a consent text is **editorial** only if the person who classifies it can state in one sentence that a user who agreed to the old text agreed to everything the new text says, and that the old text was true and complete for what the app did while it was shown. A change is **material** when it does any of the following:

- **M1, purpose:** a new or wider use of the data, a new page or feature that depends on the kind, or a purpose put differently in substance.
- **M2, categories, granularity or sources of data:** a new data item, a finer granularity (for example per prompt instead of per session), a new source (another CLI), or a wider back-fill depth.
- **M3, recipients and location:** any flow off the computer, a new storage place, a change to "not sent anywhere" or to the synchronised-folder statement.
- **M4, retention:** any change in how long data is kept or what ends it.
- **M5, who is responsible:** any change to the controller position as stated (for example "its makers do not receive it", the pointer for use at work).
- **M6, rights and how they work:** what withdraw, Clear, delete or export do; the dependency of `agent-names` on `usage-history`; what withdrawing one kind does to another.
- **M7, consequences:** the consequence of granting or of not granting, or what the app does when the user declines.
- **M8, a correction:** any change made because the earlier text, in any variant, was untrue, incomplete or misleading, however small the edit.
- **M9, scope between kinds:** merging, splitting or re-bundling kinds, or moving data from one kind to another.
- **M10, a factual claim:** a new or changed factual claim about the processing that the earlier text did not make, also a reassuring one.

A change is **editorial** only in these cases, and only when the one-sentence test above holds:

- **E1:** spelling, punctuation, grammar, capitalisation.
- **E2:** layout and formatting: line breaks, order of sentences within one part, headings. Nothing is added or removed.
- **E3:** replacing a word with a plain-language equivalent of the same scope.
- **E4:** aligning one variant's wording with a meaning the other variants of the same version already state truly, where the old wording of that variant was true (if it was untrue, incomplete or misleading, that is M8).
- **E5:** renaming a page or a control the text refers to, when its content and use stay the same.
- **E6:** a visible version marker, or changing how it is shown.

### Decisions

1. **Representation.** `textVersion` is bumped only for a material change. An editorial change becomes an immutable revision of the text, recorded per consent answer next to the `textVariant` and `surface` that the amendment of #596 (F5) added. The state machine and the API stay as they are. How the revision reaches the server is not decided. > TODO: confirm (owner: the repository owner; trigger: #549 and #555 design the answer record and the consent request). Not chosen: editing a text in place, because it breaks the immutability of decision 5 of the amendment of 2026-12-19 (which decisions 1 and 8 scope, see "What this refines") and the proof of what a user saw (Art. 7(1) GDPR); and a new version marked as editorial, because the state rules and the PUT/409 handling would change.
2. **Who classifies.** The author of the change proposes the class, editorial or material, with a one-line reason. The owner confirms it in their own message. Not chosen: the owner alone, and the author with only the reviewer checking.
3. **In doubt.** A change is material, unless the owner confirms it as editorial. Not chosen: deciding case by case.
4. **Narrowing.** A change that narrows the text (less data, less text) is editorial only if the narrowing of what the app collects ships in the same release, with a test that proves the code collects no more than the text says. Otherwise it is material. Not chosen: always material, and always editorial.
5. **Review of a material change.** Every material change goes through the AI-assisted text review again, like the first texts (compliance gate of the amendment of 2026-12-19, as the amendment of #596 applied it to the texts of `usage-history` and `agent-names`). This settles that the gate covers a material change to an existing kind, which the gate's wording ("each later kind") did not say. It is an AI-assisted review, not a review by a privacy officer or a lawyer. Not chosen: confirmation by the owner alone, and a repeated review only for a change of responsibility, of rights or of an untrue text.
6. **Where the class is recorded.** The class, the reason and the owner's confirmation are recorded in the text source, next to each text and revision, and a test fails when a shipped text changes without them. Users see the history in a section "Consent text history" of the user guide. It is a list of text changes, not a report of the developer's work. Not chosen: recording only in the pull request body, which can be edited after the merge, and recording in both places.
7. **Written down now.** The rule is recorded now, in this amendment. The revision field and the guard test go to #549, the history in the user guide to #555. Not chosen: only the ADR rule and a hash guard now, with the record built at the first text change.
8. **From when a text is immutable.** A text is immutable from the first non-preview release. The premise is that preview builds are not public, because the owner will make them drafts. > TODO: confirm (owner: the repository owner; trigger: the owner sets the previews to draft). Not chosen: immutable from the first published pre-release, and from every merge to main.
9. **Translations.** There is no rule now. It is decided when a translation is planned. Owner: the repository owner. Not chosen: a translation is always material, and always editorial with the language recorded.

### What stays open

- Whether the shared version number that the kinds of the consent catalogue (decision 11 of the amendment of 2026-12-19) have in the draft pull request #605 is intended, since decision 11 gives each kind its own `textVersion`. > TODO: confirm (owner: the repository owner; trigger: the #549 review).
- What the EDPB guidelines 05/2020 on consent and the Article 29 Working Party transparency guidelines (WP260 rev.01) say about editorial changes to a consent request. The documents of the review cite these paragraphs. `docs/privacy/privacy-review-findings.md` cites EDPB 05/2020 para. 90 (new consent when purposes change; pausing writes until a new text is answered), para. 123 (a controller cannot retrospectively fall back on another basis where consent proved invalid; cited in Point 4 for a text change that fixes a defective earlier text, the case M8 covers) and WP260 paras. 29 to 31 (changes must be communicated actively, separately from other content, before they take effect). `docs/privacy/privacy-review.md` lists EDPB 05/2020 paras. 42, 60, 64, 90 and 113 to 114, and WP260 paras. 13, 29 to 31 and 35 to 36, among the sources of the check of the final texts. `docs/privacy/second-review.md` lists EDPB 05/2020 paras. 21, 22, 42, 60, 64, 90, 104, 107, 108, 113, 114, 117, 119 and 123 and WP260 paras. 13, 29 to 31 (changes) and 35 to 36. None of the three says what those paragraphs say about editorial changes. `privacy-review.md` says the sources were read through a fetch tool that returns a model-made rendering of each page, "not always its raw text", and sometimes a stored copy from an earlier date; `second-review.md` says the paragraph numbers were checked against those renderings, not raw PDFs. The criteria above rest on the GDPR articles and on those citations, not on a reading of the guidelines. > TODO: confirm (owner: the repository owner; trigger: the privacy review of the final texts, #555).
- The questions already open in the amendments of #543, #562 and #596 stay open, among them whether consent is sufficient as the basis. > TODO: confirm (owner: the repository owner; trigger: the recorded outcome of the AI-assisted review before the first-release pull request of #69 is merged, as the compliance gate of #543 says, or a later review by a privacy officer or lawyer, as the amendment of #596 says).

### Consequences of the amendment

- The texts, the answer record and the guard test can be written against a recorded rule. Owner: whoever implements #549. Trigger: the #549 pull request (the pull request #605 is a draft, and its answer record has no revision field).
- #549 adds the revision to the answer record, the class, reason and confirmation per text and revision in the text source, and the test that fails when a shipped text changes without them. Owner: whoever implements #549. Trigger: the #549 pull request.
- #555 adds the "Consent text history" section to the user guide, a line to its GDPR checklist for the split of text changes, and how the prompt tells the server which revision it showed. Owner: whoever implements #555. Trigger: the #555 pull request.
- A text is never edited in place after the first non-preview release. A material change needs a new `textVersion`, a new prompt and a new AI-assisted review. Owner: the repository owner. Trigger: each change of a shipped text.
- The rule rests on an AI-assisted review. If a privacy officer or lawyer reviews the design later, their outcome replaces it by a new amendment. Owner: the repository owner. Trigger: such a review.

## Amendment 2026-12-24: a notice for stored data without a consent record (#711)

This amendment records the owner's decision in #711 and his answers on its open points. They are choices on scope and on the screens, not legal conclusions, and nothing here says that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are.

**What this changes.** Decision 5 of the amendment of 2026-12-19 (#543) says that after a missing or unreadable `consents.json` the app asks again, and that a decline in that re-ask keeps the stored data. The amendment of 2026-12-20 (#596), F7 and F22, records that the owner did not offer deletion as an equal choice and chose one neutral, muted line on the Settings card. This amendment replaces that for stored data without a consent record.

**Decisions.**

1. While usage history or names are stored and the consent record holds no permission and no withdrawal for them, the dashboard shows a notice that explains what happened: the file with the answers is missing, cannot be read or holds no permission for them. It follows what is stored and what is on record, not the reason the record is lost, so it stays after the unreadable file is put aside and after a restart. A decline does not end it.
2. The notice offers three choices: remove the stored data, with a confirmation; give permission again; or restore the file. The user restores the file by hand, with the steps in the notice. The app has no restore button and no new route.
3. Until the user chooses, nothing new is stored, nothing is deleted and the notice stays. A Clear that the user confirmed earlier and that was interrupted is still finished at start-up, because it carries out an earlier choice.
4. The consent question does not open by itself while the notice shows; the notice takes its place.
5. Removing uses the existing withdrawal, so it also records the withdrawal and, for usage history, deletes the names, the project key, a consent file that cannot be read and the consent files that were put aside.

The muted line stays in the server's notices and is not shown beside the new notice.

**Options not chosen.** A restore button: it needs a new way to change the consent record. Restoring by itself at start-up: it is not the user's choice, and an older copy could bring back a permission that was withdrawn later. Letting the question open and keeping the notice after it: closing the dialog would record a decline in a new file that then stands in the way of a restore. Deleting names at start-up (option (b) of #711): the owner decided that nothing is deleted until the user chooses.

**Consequences.** Removal is as reachable as keeping the data, which answers the part of the named gap of F7 and F22 about a lost record; the gap about a declined new text (F6) is unchanged. Data can still be held without a shown consent for as long as the user does not choose; no period ends it. Whether that is acceptable stays with "What stays open" of the amendment of 2026-12-20. > TODO: confirm (owner: the repository owner; trigger: the review of the changed texts under #653)

## Amendment 2026-12-24: outcome of the review of the final consent texts, and the open points that are now settled (#654)

This amendment records the outcome of the review of the final consent texts (finding F1, #653), the limitations the owner accepts for the first release, and the owner's decisions since the amendment of 2026-12-21 (#611). It lists which open points of this record are answered, with the evidence, and which stay open. The review is an **AI-assisted review, not a review by a privacy officer or a lawyer.** The decisions are the owner's choices on scope, not legal conclusions. Nothing here says that consent is a sufficient basis or that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it, and there this amendment decides.

Statements about the code were read at commit `d44f14a5` (#734), unless another source is named. That commit contains #693, #721, #722 and #730. The pull requests were not merged when this was written. The first layer of both consent texts changed after that commit (see "The first layer after the acceptance"). On 2026-12-24 the owner accepted the new first layer of both consent texts as at commit `30f3be18`, including the sentence "If one holds such a term, it is better to say no." in the names text, in the owner's own message in #653. The commit on the main branch that holds them: > TODO: confirm (owner: the repository owner; trigger: the merge of the stack)

### Outcome of the review (F1)

- **What was reviewed.** An AI model that wrote none of the texts reviewed the texts and screens of `usage-history` and `agent-names` at commit `749df317` (#722). The report is in `docs/privacy/f1-review.md`, with the texts in `docs/privacy/f1-texts-appendix.md` (#727). It lists its own limits: it ran nothing, did not recompute the text pins and saw part of the screenshots.
- **Findings.** 2 blocking, 14 "should fix" and 16 notes. The blocking ones were: the stated purpose did not cover all stored figures (B1), and the promise that a stored session of the app itself is removed at the next run was untrue when its transcript was already gone (B2).
- **What followed.** For B1, figures without a current purpose are no longer stored (ADR-0008, amendment of #728), and hook runs and failures stay, with a Hooks card (#729, #736). For B2, the removal was repaired and the app records its own Copilot CLI sessions before a run (#728, #730). The texts and screens were changed in #734.
- **Acceptance.** On 2026-12-24 the owner accepted F1 and the two consent texts, `usage-history` and `agent-names`, version 1 revision 1, as of commit `d44f14a5`, in the owner's own message in #653. That acceptance does not cover the texts whose first layer changed after it (#653, 2026-12-24). The owner accepted that new first layer as at commit `30f3be18` in a later message of the same day in #653.
- **Changes after the reviewed commit.** All 24 texts differ between `749df317` and `d44f14a5`. The owner decided on 2026-12-23 that the same procedure checks only the changed text or screen after the F1 commit, recorded in #653. The check is recorded in #653, comment 8045535246 (2026-12-24). It is an AI-assisted re-check on a scratch merge that held #734 at `36199fec`, and it found 0 blocking, on the condition that the owner records K1 and K2. The texts changed after it, for two of its findings (R1 and R3), were covered by a delta review on #734 that passed at `d44f14a5`.
- **What F1 says it cannot decide.** Whether consent is sufficient; whether it is free under an employer; who the controller is and whether the household exemption applies; whether the answer record is enough for Art. 7(1) GDPR; how long proof may be kept after a withdrawal; and whether data without a permission on record may be kept without an end date. See "What stays open".

### The first layer after the acceptance

After the acceptance the owner had the first layer of both consent texts changed, before 1.12.0 (#653, two comments of the owner of 2026-12-24). The second layer ("More information") and the own-sessions block are unchanged. Version 1 revision 1 is edited in place, because no release has shown these texts yet; `Released` and `Confirmation` were emptied for the change and filled again after the owner accepted the new first layer (decision 6).

- **A first paragraph in bold.** It says that after a yes the usage history, or the names, are kept in local files on the computer; that Session Insights itself never sends the sessions or these files anywhere; and that it hands session data, prompts included, to the user's own AI tool only when the user starts a report or analysis, which then sends it to the AI service it is set up to use. For the names it says that this data can include the names. A synchronised folder and a network location are part of the bold paragraph.
- **Why the report is named.** The earlier texts said that Session Insights sends the data, or the names, to nobody. A report or analysis that the user starts gives session data to the user's own AI tool, and a Copilot CLI report holds the names of skills and subagents, so that sentence is gone from both texts.
- **Labels.** "If you say yes" and "If you say no" replace "The consequence of granting it" and "The consequence of not granting it". This replaces the sentence "The word is \"consequence\"" in decision 11 of the amendment of #543. The texts still explain both consequences.
- **Names advice.** A name that holds a person's or a customer's name is kept. The text asks the user to consider whether they want that and whether their employer is fine with it, and to say no if not. It still asks not to use health, religious or similar terms in the names the user chooses. For names that are already in the transcripts, which are kept too, it says that if one holds such a term it is better to say no, and, when names are already kept, to delete them in Settings. This is softer than the earlier wording, "do not give this permission".
- **Passages this changes.** Where item 8 of the original decision and the amendments of #543 and #596 say that nothing leaves the machine, that Session Insights sends the data nowhere or that it sends nothing, this holds for what Session Insights does on its own with the sessions and the stored files. It does not hold for a report or analysis that the user starts. Item 8 of the original decision also says that "no kind holds another person's data": with the choice under "Names advice" the user may keep a name that holds the name of a colleague or a customer. F13 of the amendment of #596 says that the `agent-names` text "advises against names with personal or customer names": the text now asks the user to think about such a name and whether their employer is fine with it, and to say no if not. Whether the user's own permission can cover such a name stays open below.

### Limitations the owner accepts for the first release

The owner accepted these for 1.12.0 in #653, by the labels used there. Accepting a limitation settles scope only.

| Label | Limitation |
|---|---|
| K1 | When the consent record and then the stored Clear time are both lost, cleared usage can be stored again. To be repaired later (#652). |
| K2 | Uninstalling can leave files behind, also in the default folder, and not every text variant says so. See the exceptions below. |
| K3 | The screenshots of "More information" show earlier wording of the texts. The outdated screenshots were replaced after the acceptance, in #734 (2026-12-24). The first layer changed again after that, so the screenshots of the two questions are outdated until they are replaced. |
| S14 | Stored data without a permission on record has no end date (decision 4 below). |
| S7 | After a declined new text, no message says that the earlier permission still applies (decision 5 below). |
| N2 | There is no time limit on the permission and no reminder. |
| N11 | The screen shows version 1; the record says 1.1. |
| N13 | Two lines on the Trends page come close to a judgement. The owner had both card lines reworded after the acceptance, in #734 (2026-12-24). |
| N15 | The figures beside the names question are those of the usage history. |
| R4 | Own sessions behind a link to a network location are not read, and the app does not say so yet (#739). |
| R5 | A damaged list of the app's own session ids is read as empty, so such a session can be stored (#743). |
| R6 | The privacy review checklist still asks for things the texts no longer contain. |
| R9 | The second layer of the texts became longer. |

**The uninstall exceptions (K2).** These add to F9 of the amendment of 2026-12-20 (#596) and to the sentence on the uninstaller in the amendment of #562.

- Default data folder: the uninstaller starts the removal of the folder after it has closed, and reports nothing about a file that could not be deleted. The three text variants for a default folder say "until you uninstall" without an exception.
- Configured data folder: only files that Session Insights created are removed (#597), and the uninstaller names what stays. A folder it cannot reach, a file it cannot delete, a link, and a data folder that was configured earlier are not cleaned. The three variants for a configured folder say "unless it cannot reach the folder or delete a file".

### Decisions

1. **A withdrawal empties the folder list of earlier answers.** The amendment of 2026-12-20 (#562) calls the answers in `consents.json` "an append-only list of answers". One exception now exists. A withdrawal of `usage-history` adds its own answer and, in the same write, empties the `folders` list inside `folderConfirmation` of every earlier `usage-history` answer. That list holds, per confirmed folder, which source it is for, why the flag was raised and a keyed code of its location. The answers, their times, their other fields and the empty list stay, so the record still says that a confirmation was given, but no longer for which folder or why; no answer is removed. After the history is deleted, the key of the codes (`folder-confirmation.key`) is deleted as the last step. When the key cannot be deleted, the withdrawal stays recorded and is reported as not finished, and the next start or the next grant repeats it. A Clear and a withdrawal of `agent-names` keep the codes and the key. This is the owner's decision of 2026-12-24 (S11, #728); the mechanics are in the ADR-0008 amendment of #728.
2. **The confirmation has its own field.** F5 of the amendment of #596 lists "flag with confirmation" as a text variant. It is not one. The own-sessions confirmation is kept in the optional field `folderConfirmation` of the `give` answer, next to the text variant. The variants say only where the data is stored, and there are six: default, configured, synchronised configured, synchronised default, network configured and network default folder. Each answer also records the revision, the form of the text (normal, or with stored data) and the surface. The owner decided this on 2026-12-22 (#654). F1's view is that the separate field does not change what Art. 7(1) asks, on the condition that the record shows which version and revision of the confirmation block was shown. The block is pinned with the `usage-history` text, so a change of the block must raise that version or revision. Whether the record is enough stays open.
3. **No question while a session folder cannot be checked.** This is an exception to decision 5 of the amendment of 2026-12-19 (#543), "the app asks again", and to "asked at first start" in its decision 1. When a folder flag is raised and the check failed or a flagged folder could not be resolved, the consent question does not open for either kind, also not after a lost record with stored data, because a grant would be refused. The Settings card explains it. This stands next to the amendment of #711, under which the question does not open while its notice shows. The owner decided this on 2026-12-23 (#654).
4. **No end date for data without a permission on record.** Data and names that are stored while no permission is on record stay until the user removes them, gives permission again or restores the file (amendment of #711). No period ends it. This is the owner's own choice (S14, #653), made knowing that whether it is acceptable is a legal question that nobody in this process can decide. That question stays open.
5. **The message after a declined new text is a condition for version 2 (S7).** F6 of the amendment of #596 adopted a plain message that the earlier permission still applies, with withdraw in the same place, as a requirement for #549 and #555. It is not built. The Settings card says only that the user did not accept the changed text. The case cannot occur while version 1 is the only version. The message must be there before a text version 2 of either kind ships.
6. **What "released" means.** Decision 8 of the amendment of 2026-12-21 (#611) and its "What this refines" speak of the first (shipped) non-preview release. A text is released, and from then on immutable, with the first non-preview release in which a screen shows the text (owner, 2026-12-21, #615). `Released` holds that version in the form `x.y.z`, never a preview, and needs `Confirmation`, the owner's confirmation with issue and date; a test checks both. In #653 the owner named `Released` 1.12.0 and `Confirmation` #653 2026-12-24 for the texts as accepted then, and commit `8a2e5411` (#734) set both fields. The first layer changed after that and both fields were emptied. After accepting the new first layer as at commit `30f3be18`, the owner wrote in #653 that `Released` 1.12.0 and `Confirmation` #653 with the date of that message (2026-12-24) may be filled in, with the record pins changed for that and every check still running.
7. **One release.** The owner decided that #693, #721, #722, #730, #734, #735, #736, #740 and this amendment ship together, with no release in between. This replaces the order in #653 and #654, in which this amendment was merged before #555.
8. **Texts that differ from earlier passages.**
   - The amendment of #596 says that the texts "point to the user guide for use at work". They now hold a section "Use at work" themselves and no longer point to the guide. The guide keeps its own section.
   - Decisions 3 and 11 of the amendment of #543 name the `agent-names` data "names of agents, skills and plugins". The text asks for the names of subagents, skills and plugins.
   - The choice to leave out single names was considered and dropped by the owner (#731). F13 of the amendment of #596 stays: no allowlist, and names are stored as written.
9. **Whose sessions the folders hold (F3 of the amendment of #596), as built.** A configured folder that is not the user's own is refused at start (#643). An inherited `CLAUDE_CONFIG_DIR` or `COPILOT_HOME` is refused at start for what raises the folder flag; an own folder outside the profile on a local fixed drive is accepted (#658). A default folder only raises the flag. While a flag is raised, a grant of `usage-history` needs the confirmation, and writing pauses until it is given (#657). A link below a session folder is not read when its target is on a network location or a device name, or raises the flag; only a count is logged, and no flag is raised for it (#740, commit `6aabe97d`).

### Points handed over from the own-sessions confirmation (#657)

Six points about the confirmation were left to F1 and this amendment. The views are those of the AI-assisted review.

- **Keeping the codes after a withdrawal.** F1 found no reason for it. The codes and the key are now deleted (decision 1).
- **Whether the text must say that a code is kept.** F1: yes. The own-sessions block and "What stays after deleting" say it, and say that switching usage history off deletes the code and the key.
- **A folder that belongs to someone else.** F1: the code can relate to that person, and the user's permission does not cover them. This stays open below.
- **The key on a synchronised data folder.** The keys are still stored with the files, so a sync client copies both, and the key then gives little protection against whoever holds the copy. The `usage-history` text says that whoever can read the files can check whether a code belongs to a folder they know.
- **The app's own sessions while storing is paused.** One that is already stored stays until storing resumes; the text says so. A pause has no end date. Clear and withdraw stay available.
- **The confirmation in its own field.** See decision 2.

### Editorial changes and the guidelines

The amendment of #611 left open what the guidelines say about editorial changes to a consent request. F1 read the primary documents. This is an AI-assisted reading, not legal advice.

- EDPB Guidelines 05/2020 on consent contain no explicit exemption for editorial changes. Paragraph 110 says that the original consent is no longer valid when "the processing operations change or evolve considerably". Paragraph 90 asks for a new consent when purposes change or are added.
- WP260 rev.01, paragraph 29, names "corrections of misspellings, or stylistic/ grammatical flaws" as an example of changes that are not substantive or material. It is a guideline on transparency, not on consent.
- The editorial path of #611 rests on that example and on the logic of paragraph 110. The cases E4, E5 and E6 are not among the examples; they rest on the one-sentence test of #611 itself.
- Under the controller position of #596 the maker is not the controller, yet the maker classifies a change to a consent text. This is a design rule that the maker applies on the user's behalf, not a conflict with a guideline.
- **Limit of a correction (M8).** A correction asks for consent again from then on. It cannot cure processing that was done under a defective earlier text. EDPB 05/2020, paragraph 123, does not allow a controller to use legitimate interest afterwards to justify processing when the consent proves to have problems. This states a limit; it is not a claim of compliance.

### Open points that are answered

| Passage | Answer | Evidence |
|---|---|---|
| #543, decision 7: salt file lost or unreadable | Writing pauses, nothing is deleted, the user can start a new project key | Amendment of #562 |
| #543, decision 7: a new text version granted after a Clear | It brings back nothing from before the Clear | Amendment of #562 |
| #543, decision 11: wording and pages, for `usage-history` and `agent-names` only | The consent texts; the Trends page, its "Usage by name" card and its Hooks card | #653; #550, #70, #640, #729 |
| #543, open points, and #562: who the controller is | Answered as a position, without a legal determination; its point 4 stays open | Amendment of #596 |
| #543, open points: retention of `consents.json`, as far as #69 goes | The app never deletes it; the uninstaller removes it, with the exceptions above | Amendments of #562 and #596 (F9); #597 |
| #562: the configured-root case | The uninstaller removes the app's own files there | #596 (F9); #597 |
| #543, consequences: the three explanations, for the first two kinds | They are in the texts | #634, #734 |
| #543, consequences: the export note | The export screen says that the app cannot protect a saved copy | #693 |
| #596, F6: who classifies a text change, and where it is recorded | The author proposes, the owner confirms; recorded in the text source, with a guard test | Amendment of #611, decisions 2 and 6; #638 |
| #611, decision 1: how the revision reaches the server | The answer request carries version, revision, variant, form and surface; an unknown version or revision is refused | #638, #693 |
| #611, decision 8: previews are drafts | Release runs 1172 and 1174, after the merge of #636, each made an unpublished draft without a tag. Preview 1167 came from a run that started before it. The older public preview releases were deleted; their tags stay | #636; the check recorded in #654 on 2026-12-22 |
| #611, open point: shared version number | Each kind has its own version | #615, #638 |
| #611, open point: the guidelines | See the section above | F1 (#653) |
| #596, open point: the review of the final texts | Done as an AI-assisted review and accepted by the owner for the texts at `d44f14a5`; the changed first layer was accepted by the owner as at `30f3be18` | #653 |

Two passages name work that moved: decision 7 and the consequences of the amendment of #611 give the revision field and the guard test to #549; they were built in #638.

### What stays open

F1 or an answer of the owner does not close these.

- Whether consent is sufficient as the basis, for these two kinds and for the later kinds. It was examined in AI-assisted reviews (#588, F1) and is not settled. > TODO: confirm (owner: the repository owner; trigger: a review by a privacy officer or lawyer)
- Whether the answer record is enough to show consent (Art. 7(1) GDPR), including the separate confirmation field and data held while no record can be shown. > TODO: confirm (same owner and trigger)
- Whether data without a permission on record may be kept without an end date (decision 4). > TODO: confirm (same owner and trigger)
- Whether a person who processes only their own data outside a household has duties towards themselves (#596, controller position, point 4). > TODO: confirm (same owner and trigger)
- How long proof of consent may be kept after a withdrawal, and whether a folder code can concern someone else when the folder is theirs. F1 calls the codes pseudonymous, not anonymous. > TODO: confirm (same owner and trigger)
- Whether the user's own permission can cover a third person's name in the names of subagents, skills and plugins. S4 in `docs/privacy/f1-review.md` says that it cannot stand in for a third person's. > TODO: confirm (owner: the repository owner; trigger: before the release that ships these texts, or at the next privacy review)
- Whether a later "Delete all" removes `consents.json`. > TODO: confirm (owner: the repository owner; trigger: the issue that designs Delete all)
- One withdrawal reaching another kind in the shared month files. > TODO: confirm (owner: the repository owner; trigger: before another kind writes to `snapshots/`)
- For `prompt-records`, `effort-ratings` and `build-test-outcomes`: the wording, the pages, the three explanations and the delete behaviour, and the retention of `build-test-outcomes`. > TODO: confirm (owner: the repository owner; trigger: the storage design and the consent screen of each kind)
- Whether the text of each later kind gets the same AI-assisted examination before its screen ships. > TODO: confirm (owner: the repository owner; trigger: the first consent screen of a later kind)
- The draft legitimate-interest assessment of item 8. It is relied on for no kind; per-session and derived records are not stored. > TODO: confirm (owner: the repository owner; trigger: an amendment that stores such records)
- The points of the original decision that depend on the database: the publish size with SQLite, the test that a deleted name cannot be found and the cost of `VACUUM`, and backup and the encrypted fields. > TODO: confirm (owner: whoever implements #252; trigger: #252)

### Consequences of the amendment

- After a withdrawal less can be shown about an earlier confirmation than before it: only that one was given, and when. Owner: the repository owner. Trigger: a review by a privacy officer or lawyer, together with the open point on the answer record.
- The S7 message is built before a text version 2 ships. Owner: the repository owner. Trigger: the first material change of either text.
- The accepted limitations have their own follow-ups: #652 (K1), #739 (R4) and #743 (R5). A flag for skipped links stays with #659. Owner: the repository owner. Trigger: after 1.12.0. K2, K3 and R6 have no issue named in the acceptance. K3 needs none, because the outdated screenshots were replaced, and N13 needs none, because the two lines were reworded. > TODO: confirm (owner: the repository owner; trigger: after 1.12.0)
- After the release the two texts are not edited in place. A material change follows the amendment of #611: a new version, a new question and a new AI-assisted review. Owner: the repository owner. Trigger: each change of a text.
- If a privacy officer or lawyer reviews the design later, their outcome replaces the positions here by a new amendment. Owner: the repository owner. Trigger: such a review.

## Amendment 2026-12-28: storage design of the developer-insights kinds (#619)

This amendment gives the storage design that decision 11 of the amendment of 2026-12-19 (#543) asks for, for the three consent kinds `prompt-records`, `effort-ratings` and `build-test-outcomes`; the metric definitions in `docs/metrics.md` give the purpose. The decisions below are the owner's decisions of 2026-12-20 and 2026-12-21, and he refined decisions 1, 10 and 15 on 2026-12-28. They are choices on scope, not legal conclusions, and no human privacy review has taken place. Nothing here says that consent is a sufficient basis or that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it, and there this amendment decides.

**Own files only.** Where this amendment says that a folder or its files are deleted, or count as data, it means the files the app wrote, and the folder only when it is then empty, as the ADR-0008 amendment of #695 decides for `snapshots/` (the refinement of decision 1 of 2026-12-28). A month file with a newer `schemaVersion` is the app's own.

### The owner's decisions

1. **Per-prompt folder.** Per-prompt records live in their own folder `prompts/`, with one JSON-lines file per month (`prompts/YYYY-MM.jsonl`), under their own consent kind `prompt-records`. They stay out of the database and out of `snapshots/`. Withdrawing that consent deletes the app's own files in the folder, and the folder when it is then empty (ADR-0008, #695; this part is the refinement of 2026-12-28).
2. **Insights salt.** The three kinds share their own project-hash salt, separate from the ADR-0008 salt. It is deleted when the last of the three consents is withdrawn.
3. **Database folder.** The database is `insights/insights.db`, in its own folder with the user-only access rule on the folder, so the `-wal` and `-shm` files inherit it.
4. **A delete stays deleted.** A per-kind delete without withdrawing the consent stays deleted. Only new sessions are added afterwards. The data comes back only after a withdrawal and a new grant.
5. **Only the listed fields.** Only fields named in `docs/metrics.md` are stored. Prompt length in words and event flags are not stored. A field added later first changes `docs/metrics.md`, then makes a small format version bump. Old sessions are back-filled for it only where the kind's consent allows.
6. **Retention.** A fixed 12 months for all three kinds, with no setting and no screen. For effort ratings the term runs from the session's day (decision 15). A user-adjustable term may be a later issue.
7. **Outcomes folder.** Build and test outcomes live in their own folder `outcomes/`, with one JSON-lines file per month, like the per-prompt records. The database holds only the user's effort ratings.
8. **No agent working time.** `agentWorkingMs` is not stored, until a separate decision brings it back. For Claude it includes permission waits, whose duration ADR-0029 item 5 does not store, and #593 does not use it.
9. **A lost or unreadable insights salt.** A missing insights salt while insights data is present, and an unreadable salt file in any case, pause writing of all three kinds and delete nothing. With no insights data left and no salt file, a salt is simply created again: nothing is left to link it to. The user can start a new salt, which shows as a marked break through `saltId`. This is the same pause as for the ADR-0008 salt in the #562 amendment; unlike that rule, a missing salt with no insights data left is created again.
10. **Delete all insights data withdraws first.** "Delete all insights data" first records a withdrawal for each of the three kinds that has consent, then deletes the app's own files of those kinds, and each folder when it is then empty (this limit is the refinement of 2026-12-28). The app asks for consent again afterwards. Without the withdrawal, a kind that is still given would read everything back in from the transcripts at the next start.
11. **A rating after a delete.** After a delete of effort ratings, the user may rate an older session again. A rating is the user's own new input, and ratings are never back-filled automatically, so decision 4 governs back-fill only. Effort ratings get no delete watermark.
12. **Build and test outcomes are not derived data.** They are counts read directly from the user's own transcripts, per category of a fixed, versioned list (`allowlistVersion`), and rebuilt by reading the transcripts again. So decision 7 fits this record: "What we will not do" (no derived data in the JSON-lines files) and the Derived row of item 4 do not cover them.
13. **Rating identity.** An effort rating is identified by `source` and `sessionId`: one rating per session, with no generated id and no new field. For effort ratings this replaces the "generated opaque id" of item 4; other user-entered rows are not decided here.
14. **A renamed-aside database copy.** A corrupt database is still renamed aside and reported (item 3). The copy is deleted at the next daily purge after it was renamed aside, so within a day. Nothing is kept longer than 12 months, and there is no exception to decision 6.
15. **The session day of a rating.** When the user rates a session, the rating also stores the local day of that session's first prompt (`day`), and it counts in the ISO week of that day (the choice of the first prompt is the refinement of 2026-12-28). So a week never shows more rated sessions than it has. This adds one field to effort ratings: `docs/metrics.md` lists it first (decision 5), and its user is the weekly count of rated sessions. The number of rated sessions and the number of sessions beside it use the same day (#593).
16. **Erasure of a file the app cannot write.**
    - A per-prompt or outcomes file written by a newer version: a per-kind delete, a withdrawal and the purge proceed.
    - A database written by a newer version (item 2: read-only, never altered) is never changed in place. It is only ever deleted as a whole file.
      - An erasure the user starts (a delete, "Delete all insights data", or a withdrawal that offers it) deletes the file with an explicit extra confirmation. The confirmation tells the user that the file comes from a newer version and may hold more data, and that everything in it is deleted. The confirmation is the requested deletion itself.
      - A delete or "Delete all insights data" without the confirmation does nothing at all and answers that the confirmation is needed: all or nothing.
      - A withdrawal of effort ratings without the confirmation (for example through the consent screen) is recorded at once. The app records a notice, and the next purge run after that notice deletes the whole file.
      - The automatic 12-month purge cannot wait for a click. It deletes such a database without asking, after a notice to the user. A database whose ratings the app cannot date counts as past retention.
    - A corrupt database: its renamed-aside copy is deleted at once by a delete or a withdrawal of effort ratings that runs, and otherwise as decision 14 says. When a delete does nothing because a newer-version database is in its scope and was not confirmed, a corrupt copy beside it is deleted by the next daily purge after its notice, not by that delete. This is a deliberate exception to "at once", for that case only.

### Layout

`prompts/`, `outcomes/` and `insights/` (holding `insights.db` and the insights salt), each with a user-only access rule on the folder, sit next to `snapshots/` and `consents.json`, which do not move. This changes the location in item 1 ("in the data root") for the database, the "renamed aside (not deleted)" of item 3 (decision 14) and the placement of per-prompt records in the month files of ADR-0008 (decision 1). Grouping of repositories is not part of this design.

Decisions 1 and 7 close, for these three kinds, the open point of the #543 amendment on one withdrawal reaching another kind's data, as the #596 amendment re-lists it.

### Per kind: identity, retention and delete

- **`prompt-records`.** `source`, `sessionId` and `promptId`, as in item 4. Kept 12 months (decision 6). Delete and withdrawal as below, with the two watermark copies and the marker.
- **`build-test-outcomes`.** Identity `source`, `sessionId`, `day`, `commandCategory` and `allowlistVersion` (the key that #631 gives its store). Kept 12 months (decision 6), which sets the retention that decision 11 of the #543 amendment left missing. Delete and withdrawal as below, with the two watermark copies and the marker.
- **`effort-ratings`.** Identity `source` and `sessionId` (decision 13). Kept 12 months after `day` (decision 6), which changes the "until the user deletes it" of item 4, as decision 11 of the #543 amendment allows a later amendment to do. No watermark (decision 11 above).

Every purge of the database sets `secure_delete`, runs a WAL checkpoint and logs no record content.

**Effort ratings and `day`.** The rating write takes the session's `day`, which is required, and sets `ratedAt` itself. It refuses a `day` later than the local day of `ratedAt`, and a `day` already past retention, so a session whose first prompt is older than 12 months cannot be rated. A changed rating keeps its `day`. Ratings are purged 12 months after `day`: `day` is never later than the day of `ratedAt`, so neither the rating nor the session day it describes is kept past 12 months, the same measure as the other two kinds. `day` is in the database's first schema, so no format version bump and no back-fill apply to it.

### Delete mechanics

These apply decision 4 and the ADR-0008 amendments of #544 and #562 and change no Accepted text.

- A per-kind delete writes its time to two copies (the kind's `cleared.json` and its entry in `consents.json`); the later time wins; a missing copy is rewritten from the other; an unreadable copy pauses back-fill and writing of that kind, re-adds nothing and is reported.
- A marker beside the kind's folder makes an interrupted delete repeat at start.
- The two copies and the marker apply to `prompts/` and `outcomes/`; effort ratings have no watermark (decision 11). Their per-kind delete removes the rows with `secure_delete`, a WAL checkpoint and `VACUUM`, with its own marker beside `insights/`; a repeat at start never deletes the rows again once the delete has committed, so a rating entered afterwards survives.
- A withdrawal runs inside the kind's lock, after any delete that is running, and deletes the kind, both copies and its marker. For effort ratings it deletes the database file with its `-wal` and `-shm` files and every renamed-aside copy, because the database holds nothing else; a database from a newer version follows decision 16 (see "A file the app cannot write"). The issue that adds another kind to the database changes this to a row delete.
- A grant after a withdrawal starts with both watermark copies deleted, as in the ADR-0008 amendment of #544.
- A withdrawal stays unfinished until its delete is complete, whatever answers follow, a new consent included. The store keeps, beside each kind's folder, a record of the time of the latest withdrawal whose delete it completed, written last. A kind whose latest withdrawal does not match that record has an unfinished withdrawal: nothing of that kind is read, written or back-filled, and the export only says that its deletion is pending, until the next start, the daily run, a new grant or a delete completes it. The consent layer still records every answer at once and never waits for the store. A crash before the record is written repeats the delete, which can remove nothing new, because nothing of the kind was written meanwhile. A lost record also repeats the delete, but keeps a delete watermark that is later than the withdrawal, so nothing the user deleted comes back; ratings entered since a new consent are then lost, and so are the per-prompt and outcome rows of sessions whose transcripts are no longer on disk. A kind with no withdrawal in a readable consent record never has an unfinished withdrawal. So when the consent record itself is lost or unreadable before the delete is complete, the withdrawal is forgotten: as decision 5 of the #543 amendment says for a missing or unreadable record, nothing is deleted automatically, and the app asks again and names what is stored.

### At start, pauses and the insights salt

- At start, in this order: complete unfinished withdrawals (also those followed by a new consent) and an interrupted "Delete all insights data"; repeat interrupted deletes and rewrite a missing watermark copy, only for kinds that are neither withdrawn nor have an unfinished withdrawal; check the database; purge; back-fill.
- A pause (an unconfirmed folder flag, an unreadable watermark copy, a lost or unreadable salt, an unreadable month file) stops only back-fill and new records. The purge, a per-kind delete, a withdrawal, "Delete all insights data" and the export keep running, so retention never stops.
- The insights salt is created whenever a kind is given and no salt file and no insights data exist: at a grant, at start or before the first write, whatever the other kinds' state (decision 9). It is created only if absent, by writing a temporary file and moving it into place with a move that never overwrites, so a crash leaves no salt or a complete one. An unreadable salt file is not replaced: it pauses writing as decision 9 says, until the user starts a new salt or the file is deleted with the salt. It is deleted at the end of a withdrawal or of "Delete all insights data" only when no insights kind has consent and no insights data is left (no month file in `prompts/` or `outcomes/`, no database and no renamed-aside copy; a newer-version database whose erasure is already pending does not count), and only while the store holds the locks of all three kinds, so a grant of another kind at the same moment cannot lose it. A kind has consent while its latest `give` has no later withdrawal, also after the user declined a new text version (the #543 amendment, decision 6, and finding F6 of the #596 amendment). This covers the first grant and the grant after a withdrawal of the ADR-0008 amendment of #562, and also a grant whose notification was missed and two kinds given close together. On the normal path the salt goes with the withdrawal of the last of the three kinds. A kind that still holds data without consent (possible only after a lost or unreadable consent record) keeps the salt until that data is gone. So a lost `consents.json` does not create a new salt while insights data exists, and withdrawing all three kinds and granting one again starts with a new salt.

### A corrupt database renamed aside, and notices

A corrupt database renamed aside (item 3) holds the user's ratings. Like an unreadable consent record in the ADR-0008 amendment of #562, every renamed-aside copy is listed and exported (as a copy that could not be read), and is deleted by a per-kind delete and a withdrawal of `effort-ratings` that runs. A delete that does nothing because a newer-version database is in its scope and was not confirmed leaves the copy to the next purge run after its notice (decision 16). A database found corrupt during a delete or withdrawal of effort ratings, or at start while its delete was running, is not kept: the copy would hold ratings the user asked to delete. Otherwise a copy is deleted by the next purge run after its notice (decision 14).

The app records a notice before it renames a copy aside, and another when it deletes one. A notice holds an id, the event, the file name, the time it was recorded and, once the user has seen it, the time it was acknowledged. It holds no record content. Acknowledging a notice marks it as seen and keeps its recorded time. A notice about a file that still exists is never removed. Once the file is gone, the notice is removed when it has been acknowledged, or 12 months after it was recorded. A purge run deletes only copies whose notice was recorded before that run began, whether or not the notice was acknowledged. So the user is told even when the app closes before the notice is shown, and acknowledging a notice never keeps a copy longer.

An unreadable month file of `prompts/` or `outcomes/` is likewise kept no longer than 12 months: it is deleted once the first day of its month is past retention.

### A file the app cannot write (decision 16)

- **Which version a database is** comes from its bytes, never from a failed open. After the app's own connections are closed, the version is taken from the newest committed copy of the first page in the `-wal` file, with frames checked by their salts and checksums as SQLite's own recovery does. Without one, it comes from the main file's header. A missing or empty main file is taken as an empty database at version 0, and any `-wal` beside it is ignored. This follows SQLite's source code; the store's tests confirm it with real files. A file with no valid header in either place is corrupt. An open that fails is reported by its cause and never makes a file count as newer.
- **A newer-version file** is never renamed aside, also when it fails the integrity check, because it may hold another kind's data. Nothing in it is changed. No weekly figure reads it; only the export does. It is deleted only as a whole file, with `-wal` and `-shm`, in three ways:
  - with the confirmation, by a per-kind delete or "Delete all insights data". The confirmation is an explicit option of those operations and their API, never on by default. Without it, those operations do nothing at all, also to a renamed-aside copy beside the file, and answer that the confirmation is needed (decision 16). Before a confirmed delete removes anything, it writes a marker that records the confirmation and a fingerprint of the file, taken from file metadata only so that it also works for a file that cannot be read: the size and last-write time of the main file, and whether a `-wal` file exists, with its size and last-write time. A newer version commits into `-wal`, so the main file alone can stay unchanged while the content changes. A withdrawal that offers the confirmation writes this marker first, noting that the request is a withdrawal, then records the withdrawal, then deletes, so a crash at any step still ends with the withdrawal recorded. Files are deleted main file first, then `-wal`, then `-shm`. After a crash, the repeat at start deletes the file when the fingerprint still matches, and deletes a leftover `-wal` or `-shm` with no main file. A file whose fingerprint changed is kept and reported, and the next delete asks for the confirmation again;
  - after a withdrawal of effort ratings that did not carry the confirmation (decision 16). The withdrawal is recorded at once, a marker `insights.erase-pending` and a notice are written, and the next purge run after the notice deletes the file. While the marker exists, the file does not count as insights data for the salt, and the export only names it;
  - by the purge, without asking. A purge run that finds a rating in the file past retention, or cannot date its ratings (which counts as past retention, decision 16), records a notice, and the next purge run deletes the file.
- In the last two ways the deletion comes with the next purge run after the notice was recorded. Acknowledging the notice does not delay it.
- **"Cannot date" has a narrow meaning.** It covers only facts about the file: it has no ratings table or column, it is not a database or is corrupt, or it is in a crash state that a read-only open cannot recover. A passing failure (a sharing violation, an antivirus scan, a backup tool, a lock) never counts as past retention: the file is kept and tried again at the next run.
- **A database file the app cannot read at all** (a lock, a damaged disk sector, or an access rule that denies reading) gets no version, but is still erased. A withdrawal of effort ratings follows the path of a newer file: a notice, then deletion of the whole file at the next purge run after it. A delete without the confirmation does nothing and says the confirmation is needed; with it, the whole file is deleted at once. Only the purge's dating waits for the next run. What remains: a database file of any version that the operating system lastingly refuses to read or to delete stays and is reported at every run: one it refuses to read is kept by the purge, which cannot date it, until the user withdraws or deletes it; one it refuses to delete is kept whatever the user asks, until access is restored or the user deletes it by hand.
- Whether a read-only open of a newer database recovers a crashed `-wal` is not documented. The store's tests settle it and record its result code. If that code cannot be told apart from a passing lock, the work stops and goes back to the owner rather than guessing.
- The screen for the confirmation and the notices belongs to the Settings issue.
- In a newer-version month file the purge removes the expired lines it can date and keeps every other line unchanged. A line without a readable day counts as the first day of its month.

### Why this meets the GDPR rules, case by case

This is an AI-assisted reading, not a legal conclusion, and not a review by a privacy officer or a lawyer.

- An erasure the user asks for happens at once, because the confirmation is part of the request. Without the confirmation, the deletes and withdrawals of the per-prompt and outcomes kinds still run at once, because the newer file is not in their scope.
- A delete refused for want of the confirmation erased nothing and says why at once, so the user can resend it with the confirmation and have everything erased in that request. A corrupt copy beside the newer file is then still erased within about a day, at the next purge run after its notice, and nothing reads it meanwhile.
- A withdrawal cannot be refused, so it is recorded at once. From then on nothing reads the file (the export only names it), also when it becomes readable again later, and it is erased within about a day, after a notice: erasure without undue delay. That bound also holds when the first attempt fails, because every daily purge run first completes any unfinished withdrawal or "Delete all insights data"; when the user gives consent again before the delete is complete, because the withdrawal stays unfinished and nothing of the kind is read or written until it is, unless the consent record itself is lost before then (see the withdrawal bullet under "Delete mechanics"); and when the user acknowledges the notice at once.
- The purge keeps nothing more than about a day past 12 months: storage limitation.
- The cost falls on the user: after a notice, data a newer version put in that file is lost unless the user reinstalls that version first.
- What remains: a passing failure (a sharing violation, an antivirus scan, a backup tool, a lock) never counts as past retention: the file is kept and tried again at the next run. A database file of any version that the operating system lastingly refuses to read or to delete stays and is reported at every run: one it refuses to read is kept by the purge, which cannot date it, until the user withdraws or deletes it; one it refuses to delete is kept whatever the user asks, until access is restored or the user deletes it by hand. Every run tries the delete again.
- The owner's choices set the behaviour. They do not settle compliance, so compliance is checked, not assumed. The check is part of the acceptance of the pull requests of #252 that build the handling of a newer-version database. Each pull request argues every case it builds, names the test that proves it, and labels the argument as a reading, not a legal conclusion. The check is repeated in the privacy-review gate of the consent-screen issue for these kinds, which is what lets any of them be given. A case that fails either check is not shipped.

### Own sessions, export, delete all and uninstall

- **Own sessions only.** Back-fill and writing of `prompt-records` and `build-test-outcomes` read no transcript and write nothing while a folder flag is raised and not confirmed, following finding F3 of the #596 amendment.
- **Export.** Per kind and for all three, plain JSON with the stored fields, the user's own consent answers for those kinds and never the salt, following finding F14 of the #596 amendment. The no-network test covers the store, its writers and the consent layer (finding F20).
- **"Delete all insights data"** (decision 10) writes a marker beside the folders first, so an interrupted run repeats at start, and deletes the marker last. It records a withdrawal for every kind that has consent, including a kind whose new text version the user declined. A kind that holds data without consent (possible only after a lost or unreadable consent record) gets no withdrawal: its data is deleted as by a per-kind delete, so its watermark stays (decision 4).
- **"Deleting everything" (item 6)** also removes the app's own files in `prompts/`, `outcomes/` and `insights/` (the database with `-wal` and `-shm`, renamed-aside copies and the insights salt), and each of those folders when it is then empty, the lock files `prompts.lock` and `outcomes.lock`, the delete markers `prompts.delete-pending`, `outcomes.delete-pending` and `insights.delete-pending`, the markers `insights.delete-all-pending` and `insights.erase-pending` (the latter with the newer-version file it belongs to, decision 16), the withdrawal records `prompts.withdraw-done`, `outcomes.withdraw-done` and `insights.withdraw-done` (which "Delete all insights data" keeps, as it keeps `consents.json`), the notice record in `insights/`, and the `clearedAt` of `prompt-records` and `build-test-outcomes` in `consents.json` (for a kind without consent, as in "Delete all insights data" above: its watermark stays; the global flow itself belongs to the Settings issue, ADR-0008 amendment of #562). The uninstaller of a configured data root removes these as files Session Insights created (finding F9 of the #596 amendment, #597).

### Packages, backup and open points

- The owner approved both `Microsoft.Data.Sqlite` and `System.Security.Cryptography.ProtectedData` again on 2026-12-20, and each is added only where it is used. #252 adds only `Microsoft.Data.Sqlite`, because the database holds only effort ratings and no free text. `ProtectedData` comes with the free-text issue. So "#252 adds them" in "What we will not do" and the follow-up to measure the publish size with both packages read, for #252, as `Microsoft.Data.Sqlite` only.
- Follow-up (3), backup and encrypted fields: #252 builds a plain JSON export, no backup, and stores no encrypted field. The follow-up stays open for the free-text issue, which is the first to store encrypted fields.
- This amendment answers three points that "What stays open" of the #654 amendment lists for these three kinds: one withdrawal reaching another kind (decisions 1 and 7), their delete behaviour (decisions 4, 10, 11 and 16 and "Delete mechanics"), and the retention of `build-test-outcomes` (decision 6). Their wording, pages and three explanations stay open for the consent-screen issue.
- Not decided here: the notice for stored data without a consent record (the #711 amendment) covers usage history and names only. Whether and how these three kinds get one belongs to their consent-screen issue. > TODO: confirm (owner: the repository owner; trigger: the consent screen of these kinds)
- Not decided here: the Repository row of item 4 uses the ADR-0008 salt, so its hash does not match the hash made with the insights salt. > TODO: confirm (owner: the repository owner; trigger: the repository-names issue)
- The consent text of `prompt-records` must not name user reply time (ADR-0029 item 5). Owner: whoever writes that text. Trigger: the consent-screen issue.

### Consequences of the amendment

- Each of the three kinds has a place, a retention, a delete, a withdrawal and an export. Nothing of them is stored yet: the store is #252, and a kind can be given only once its consent screen ships. Owner: whoever implements #252, then the consent-screen issue. Trigger: those issues.
- Every delete, pause and repeat rule above has to be built and tested, which is the cost of keeping three consents independent across files and a database. Owner: whoever implements #252. Trigger: each pull request of #252.
- The insights project hashes do not match those of the usage history. The repository friction label in `docs/metrics.md` combines, by repository, interruptions (a field on the day contribution rows) with signals from per-prompt, rating, outcome and derived records, so it needs its own decision on how to match them. Owner: the repository owner. Trigger: the amendment that gives derived records a lawful basis.

## Amendment 2026-12-29: four consent kinds for AI analysis and data sources (#872)

This amendment adds four consent kinds to the catalogue of decision 11 of the amendment of 2026-12-19 (#543), for the gate that #258 builds. The decisions marked as the owner's are the owner's decisions of 2026-12-29 (#872, and #876 where named). They are choices on scope, not legal conclusions, and no human privacy review has taken place. Nothing here says that consent is a sufficient basis or that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it, and there this amendment decides.

### The four kinds

The kind name is the identifier in `consents.json`, and each kind has its own `textVersion` and its own answers (amendments of #543 and #562).

| Kind | Purpose |
|---|---|
| `ai-prompt-analysis` | The user's own AI tool labels their messages, only for the analyses the consent text names: correction, repeated ask, clarifying question by the agent, and the kind of task of a session (#259) |
| `build-folder-sizes` | Show and warn how much disk space `bin`, `obj` and `node_modules` take in worktrees of the user's own sessions, and offer their cleanup (#349, ADR-0032) |
| `repository-setup` | A name only. No purpose is decided |
| `git-history` | A name only. No purpose is decided. At most the changes of the user's own sessions (ADR-0029, item 8) |

`repository-setup` and `git-history` cannot be given until a later amendment states a purpose for them. For `git-history`, item 8 of ADR-0029 also applies: it allows such measures only for the AI efficiency of the agent and the setup, never of the developer, with their own issue and definition in `docs/metrics.md`.

`ai-prompt-analysis` is the one consent kind for AI judging of the user's messages. #621 ("let my AI tool judge my messages") uses this kind and adds no second one for that judging.

The lawful basis of these kinds is consent (Art. 6(1)(a) GDPR), with no legitimate-interest fallback: they join the catalogue of decision 11 of the #543 amendment, which gives every kind that basis. Whether consent is sufficient as the basis stays open, also for later kinds ("What stays open" of the amendment of 2026-12-24, #654).

### Rules for every one of the four

- **Each kind stands alone.** It is opt-in, off by default and separately withdrawable. Withdrawing it touches no other consent and nothing that another consent covers. None of the four depends on another kind.
- **No text, no permission (the owner's decision).** The consent text of a kind ships with the feature that uses it. A kind cannot be given before its reviewed text exists, so until then it cannot be switched on. The text gives the three explanations of decision 11 and gets the AI-assisted examination that the #543 amendment describes before its consent screen ships. That is not a review by a privacy officer or a lawyer.
- **Withdrawing works on the next call or scan.** After a withdrawal, no AI call and no scan that needs the kind starts.
- **Reports and Evolve that the user starts need none of the four.** They keep working whatever the answers to these kinds are.

### The folder confirmation is per consent

- **The owner's decision:** each of these consents gets its own unticked confirmation for a session folder that may belong to someone else, at its own give. Each kind keeps the codes of that confirmation under its own key file, so that withdrawing one consent touches no other. The confirmation given for `usage-history`, and `folder-confirmation.key`, do not count for these kinds and stay with `usage-history`.
- A withdrawal of one of these kinds empties that kind's folder codes and deletes that kind's key. This follows from the separate key per kind and from what decision 1 of the amendment of 2026-12-24 (#654) does for `usage-history`.
- While a folder flag is raised and a kind has no confirmation of its own, nothing is read, measured or sent under that kind. This follows from finding F3 of the #596 amendment. **The owner's decision:** reports and Evolve keep working without the confirmation.
- This is in line with the amendment of 2026-12-28 (#619), whose own-sessions rule names only `prompt-records` and `build-test-outcomes`, and only their back-fill and writing, so it does not itself cover these four kinds. It is also in line with what #626 built: the store asks for a confirmation per kind, the one of `usage-history` does not count, and until a consent screen stores one nothing is confirmed.

### AI prompt analysis (the owner's decisions)

- A yes covers only the analyses that its text names. A new analysis asks again: a new `textVersion`, a new question and a new AI-assisted review (amendment of #611).
- Old messages are judged only when the user presses a button, never by themselves. The button requires the consent to be on. If it is off, the button first asks for the consent, with an explanation.
- Only messages sent after the user's latest consent are analysed automatically, also in sessions that are still running. Older messages are analysed only through the button.

### What this changes in the amendment of 2026-12-24 (#654)

To label a message, its text is sent to the user's own AI tool, which passes it to its AI service. Under "The first layer after the acceptance" of the #654 amendment, two passages say or assume that this happens only when the user starts it:

- "A first paragraph in bold": the texts say that Session Insights "hands session data, prompts included, to the user's own AI tool only when the user starts a report or analysis".
- "Passages this changes": the statements that nothing leaves the machine, or that Session Insights sends nothing, hold for what it does on its own, and do not hold "for a report or analysis that the user starts".

This amendment changes both: under `ai-prompt-analysis`, Session Insights also hands the text of messages to the user's AI tool without the user starting that analysis, for the messages sent after the latest consent. The statements that it sends nothing on its own do not hold for that.

**The owner's decision (#876):** no automatic analysis ships before the changed texts of #876. That change of the `usage-history` and `agent-names` texts is material under the amendment of 2026-12-21 (#611): a new version, a new question and a new AI-assisted review.

### Not covered here

- **Other people's data in messages.** A message can name other people or hold customer information. As item 8 of the original decision says for free text, the user's consent does not cover those people; for names, the #654 amendment leaves that open. How this is handled for messages that are sent for analysis is not settled. > TODO: confirm (owner: the repository owner; trigger: the consent text of #259)
- **Storing.** This amendment gives no basis for storing labels, counts or outcomes of the analysis: #621 and #854 give that its basis and its deletion. Decision 2 of the #543 amendment keeps applying until then.
- Storing folder sizes or scan results, and the basis of the cleanup audit log of ADR-0032, are not decided here. > TODO: confirm (owner: the repository owner; trigger: before #349 stores the first of these)
- The wording of the consent texts, any screen or API, and a retention for any of the four kinds are not decided here. > TODO: confirm (owner: the repository owner; trigger: the feature that uses each kind, and for retention a later amendment)

### Consequences of the amendment

- The consent layer can learn the four kinds. When this amendment was written the code knew none of them. Owner: whoever implements the parts of #258. Trigger: those issues.
- A user with a folder that may belong to someone else confirms it once per consent. That is the cost of keeping the consents independent. Owner: whoever builds each consent screen. Trigger: that screen.
- Every new key file has to be removed by the uninstaller and stay out of the export, like the existing one. Owner: whoever implements the folder confirmation for these kinds. Trigger: that pull request.
- `repository-setup` and `git-history` stay unusable until an amendment states a purpose. Owner: the repository owner. Trigger: a feature that needs one.

## Amendment 2026-12-29: consent and storage for corrections and three session counts (#621)

This amendment gives a basis for storing the outcome "correction" and three counts: clarifying questions at the start, searches before the first edit and parallel sessions. The decisions marked as the owner's are the owner's answers of 2026-12-29 on #621, among them the four of [this comment](https://github.com/qvotaxon/ai-session-stats/issues/621#issuecomment-8179969141). They are choices on scope, not legal conclusions, and no human privacy review has taken place. Nothing here says that consent is a sufficient basis or that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it, and there this amendment decides.

### The consents (the owner's decisions)

Corrections have two consents: one for AI judging of the user's messages and one for storing the outcome. The counts have two: one for questions and searches before the first edit, and one for parallel sessions.

| Consent | Covers | Name in `consents.json` |
|---|---|---|
| AI judging | Labelling the user's messages with the user's own AI tool | `ai-prompt-analysis` (amendment of #872). No second kind is added for judging |
| Storing corrections | The stored outcome of the judging | `correction-labels` |
| Questions and searches | The two counts before the first edit, and whether an edit happened | `start-of-session-counts` |
| Parallel sessions | One number per source and day | `parallel-sessions` |

The names of the three new kinds are the owner's decision.

The three new kinds join the catalogue of decision 11 of the amendment of 2026-12-19 (#543). Their lawful basis is therefore consent (Art. 6(1)(a) GDPR), with no legitimate-interest fallback. Whether consent is sufficient stays open. Each is opt-in, off by default, has its own `textVersion` and is withdrawn on its own; withdrawing it deletes only that kind. So a withdrawal of `ai-prompt-analysis` stops the judging and leaves the stored corrections, and a withdrawal of the storage consent deletes the stored corrections and leaves the judging consent. None depends on `usage-history`. This answers, for these records only, decision 2 of the #543 amendment (no kind covers per-session or derived records) and the "Storing" point of the #872 amendment.

### What is judged (the owner's decision)

Only new messages are judged; older ones only when the user presses a button. Which messages are new, also in a session that is still running, is as the #872 amendment states: those sent after the user's latest consent to `ai-prompt-analysis`.

### Stored fields and their ADR-0029 check

Only the fields below, which `docs/metrics.md` lists. ADR-0029 items 2 and 6 hold for every page that shows them: no score, rank, target or comparison with a norm, and wording about the session or the setup.

**Corrections**, one record per judged message, in `insights.db` as a derived record (item 4):

| Field | ADR-0029 check |
|---|---|
| `source`, `sessionId`, `promptId` | Identify the message. No content, no time of day, nothing about pace |
| `projectHash`, `saltId` | Describe the repository (item 3, repository labels) |
| `day` | The local calendar day of the judged message, not of the analysis. Needed for retention and for the ISO week. It holds no time of day, duration or pace (items 2 and 5); see the limits below |
| `correction` | The developer's own figure, compared only with their own history (item 3). Never a score of the person |
| `labelVersion`, `confidence` | Describe the model's judgement, not the developer |

**Questions and searches**, one record per source, session and day:

| Field | ADR-0029 check |
|---|---|
| `source`, `sessionId`, `day`, `projectHash`, `saltId` | Identify the session, its day and its repository. A session's own days are allowed (item 2); no view of working hours is built on them |
| `questionsBeforeFirstEdit` | A count of the agent's question-tool calls. It describes the session |
| `searchesBeforeFirstEdit` | A count of the agent's search and read calls. It describes the session and the setup |
| `hadEdit` | A property of the session, needed to leave out sessions with no edit |

**Parallel sessions**, one number per source and day, Claude and Copilot separately (the owner's decision):

| Field | ADR-0029 check |
|---|---|
| `source` | Keeps Claude and Copilot apart, as "Every figure is per source" in `docs/metrics.md` says |
| `day` | Needed to apply retention. See the separate check below |
| `maxParallelTasks` | The highest value of metric 9(b) among the sessions active on that day, each counted over that day's part of the session: the most other sessions of the same source that were active during one session. 0 means no other session. It is not the number of sessions active at one moment. It is not a duration or a pace |

The definition of `maxParallelTasks` is the owner's decision.

No other field is stored for this kind: no session, repository, hour or activity window.

### The ADR-0029 check of the parallel-sessions number

- **What it is for:** to describe how many sessions ran side by side (metric 9(b)).
- **Why it is not an aggregated view of when or how long the developer works (item 2):** it is one highest count for a source and day. It holds no time of day, no hours, no duration, no break and nothing about reply or decision time (item 5). Item 2 keeps a session's own activity windows and counts of sessions allowed.
- **What can still be read from it:** a day with a number is a day with a session, so a list of these records shows which days had sessions. The export shows the records as stored, as the user's own data (item 7).
- **Row #256 of item 10** is about parallel work per hour, metric 9(a), which stays computed at read time and not stored. It does not decide 9(b). Items 2, 3 and 5 do apply, and are checked here.
- **What the owner accepts, and the limits:** the owner accepts that these records show on which days AI was used ([the comment on #621](https://github.com/qvotaxon/ai-session-stats/issues/621#issuecomment-8179756568), in Dutch), and his limits are no calendar and no trend. This amendment reads that acceptance as also allowing a week's figure to show the number of days it rests on. Its limits: no calendar, no trend, no view of time of day or hours; the number of days is shown only as the sample of one week's figure, never which days, never for several weeks side by side, never compared or charted.
- **Outcome:** with those limits, this amendment finds no conflict with ADR-0029. That a number of days may be shown as a sample is a reading of item 2, which does not name it. A view of the days, or of the number of days over several weeks, breaks the rule and needs a new ADR that supersedes ADR-0029.

The per-session figure 9(b) stays available at read time while the transcripts exist. It cannot be computed from the stored numbers, so a different figure is made from them: for the last complete ISO week, per source, the median and maximum of the daily numbers, with "n days" as the sample and a minimum of 3 days. Earlier weeks are not shown or compared. That it is the last complete ISO week only, with a minimum of 3 days, is the owner's decision.

### Where they are stored

- **Corrections** are derived records in `insights.db` (item 4).
- **The three counts** get their own store, separate from the usage history (the owner's decision). This changes, for `questionsBeforeFirstEdit`, `searchesBeforeFirstEdit`, `hadEdit` and `maxParallelTasks`, the day contribution rows of `docs/metrics.md`. `interruptions` stays there and gets no basis here. The form of the store (files or database) is not decided. > TODO: confirm (owner: the repository owner; trigger: the storage issue)
- **Knock-on of #619.** Corrections add a second kind to the database. This changes decision 7 of the #619 amendment, "The database holds only the user's effort ratings". As "Delete mechanics" of the #619 amendment says, a withdrawal of `effort-ratings` then deletes rows instead of the database file, and so does a withdrawal of the corrections consent. The rules of that amendment for a database that cannot be changed row by row (a newer version, a corrupt or renamed-aside file) were written for a database that holds ratings only; how they apply with two kinds is not decided. > TODO: confirm (owner: the repository owner; trigger: the storage issue). The same holds for counts if their store is the database.

### Retention, delete and export

- **Retention follows the retention setting** (the owner's decision). #879 is to record that setting: a period the user sets, by default 12 months, with never cleaning up as the user's choice. Its amendment is not merged, so this amendment sets no period of its own and no period is in force for these three kinds. What applies if one of them is ready to be built before #879 is merged is not decided. > TODO: confirm (owner: the repository owner; trigger: the storage issue or the consent screen, whichever comes first)
- **Corrections are kept after the source conversation is gone** (the owner's decision). This changes the Derived row of item 4, "rebuilt when its sources change" and "removed with its sources; never outlives them", for stored corrections only: a correction outlives its source, and losing the source does not remove it. Nor does item 5, "After a back-fill, derived records are rebuilt from their sources", remove a correction whose source is gone. A correction whose source is gone cannot be rebuilt. The user can delete them at any time, and turning storage off deletes all of them.
- The date of a correction is `day`, the local calendar day of the judged message, not of the analysis. It is set at the first write and kept when the message is labelled again. The retention period counts from `day`, so no correction is kept because its day is unknown. A message whose day is already past the period is not stored, also when judged with the button.
- These records show on which days the user worked with AI, and how many judged messages a day had. Because of item 2 of ADR-0029, nothing per day is built on `day`: no calendar, no figure or chart per day, no number of messages per day, and no number of days. The weekly figure may be shown for several weeks and compared with the user's own median, as `docs/metrics.md` defines it, each week with its number of labelled prompts as the sample. That number is only a sample, never a figure, chart, trend or comparison of its own. The owner chose the day over the week.
- **Delete and export** exist per kind (item 6). The export is plain JSON with the stored fields and the user's own consent answers for that kind, never a salt (finding F14 of the #596 amendment). The no-network test covers these stores, their writers and the consent layer (finding F20). "Deleting everything" (item 6) covers them too.
- **Own sessions only.** Nothing is read for these records from a folder whose flag is raised and not confirmed (finding F3 of the #596 amendment).

### Consent texts

Each new text ships with the feature that uses it, and its kind cannot be given before the reviewed text exists. It gives the three explanations of decision 11 of the #543 amendment and follows its decision 4. The text for storing corrections says that they are kept after the conversation is gone. It also says that the records show on which days the user used AI, and how many judged messages each day had. The text for parallel sessions says that the records show on which days the user used AI. Each new text gets a separate AI review before release (the owner's decision), the AI-assisted examination of the #543 amendment. It is not a legal check and not a review by a privacy officer or a lawyer.

### Not decided or not covered here

- **Other labels.** The `ai-prompt-analysis` labels for a repeated ask, a clarifying question by the agent and the kind of task of a session get no storage basis here and stay unstored. They are left to #854, whose scope does not name them yet (#886 keeps them). > TODO: confirm (owner: the repository owner; trigger: the amendment of #854)
- **The plain-text clarifying question count** of metric 6. Whether it is stored, and under which consent, is not decided; until then it is not stored. > TODO: confirm (owner: the repository owner; trigger: the amendment of #854)
- **Folder confirmation.** Whether each new storage consent asks its own unticked confirmation, as the #872 amendment does for its four kinds, is not decided. > TODO: confirm (owner: the repository owner; trigger: the first consent screen of these kinds)
- **Earlier labels and sessions.** Whether labels made before the storage consent may be stored later, and whether counts are read from sessions that are older than the consent, is not decided. > TODO: confirm (owner: the repository owner; trigger: the storage issue)
- **Salt, delete watermark and "Delete all insights data".** Which project-hash salt these records use, whether a per-kind delete stays deleted, and whether these kinds join "Delete all insights data" (#619 decisions 2, 4 and 10, written for three other kinds) are not decided. > TODO: confirm (owner: the repository owner; trigger: the storage issue)
- **The issues that build the storage** (the owner's decision): #259 for the corrections and #884 for the three counts.

### Consequences of the amendment

- The four figures have a way out of "not stored yet", once a store and a reviewed consent text exist. Until then nothing changes in the app. Owner: the repository owner. Trigger: the storage issue.
- Stored corrections can outlive their conversations, so the user relies on delete and on withdrawal to remove them. Owner: whoever builds the corrections store. Trigger: that pull request.
- A user who wants all four figures stored and judged gives four consents. That is the cost of keeping them independent. Owner: whoever builds each consent screen. Trigger: that screen.
- #373 (point 3: a trend chart and a comparison with the user's median) and #593 (the per-session figure per week over the range) do not fit the stored parallel-sessions figure and need a change before the card is built. Owner: the repository owner. Trigger: before the parallel-sessions card is built.
- #259 and #256 need a change to their body before either starts. Owner: the repository owner. Trigger: before either starts.

## Amendment 2026-12-29: the user sets how long data is kept, including never cleaning up (#879)

This amendment records that the user chooses how long the app keeps data, with 12 months as the default and never cleaning up as one of the choices. The decisions marked as the owner's are the owner's answers of 2026-12-29 on [#879](https://github.com/qvotaxon/ai-session-stats/issues/879). They are the owner's choice on scope, not a legal or GDPR conclusion, and no human privacy review has taken place. Storage limitation still applies. Nothing here says that consent is a sufficient basis or that the app is compliant or lawful. The original text, status and decisions above, and the earlier amendments, stay as they are; where this amendment changes a passage, it names it, and there this amendment decides. Nothing of this is built yet: #894 builds it, and until then the app behaves as before.

### The owner's decisions

The retention period is one the user sets, including never cleaning up. It applies to every kind of data, and it is 12 months by default. After that, the owner answered five questions, one at a time. His answers are quoted literally; the text after each quote describes the option he chose.

1. History stored under the released "no time limit" text, and when the 12 months apply to it: "A". Only after the user accepts the new text.
2. Whether all kinds follow the setting: "A". A few keep their own shorter rule, even under "never": only the latest disk scan is kept, a broken database renamed aside is removed the next day, and disk alerts are removed 90 days after the incident ends. Outside the setting: the consent record, app notices, salts and keys, thresholds and dismissed items. For reports the period counts from the end of the covered period.
3. Whether saved report files follow the setting: "A". Yes, counted from creation, with the same first notice before clean-up. App logs and settings are outside the setting.
4. Which choices the user gets: "A zou goed genoeg moeten zijn" (A should be good enough). One setting on the Settings page: 3, 6, 12 (default) or 24 months, or never. When the user shortens the period, the app shows how much will be removed and asks for confirmation. A notice is shown before the first clean-up.
5. What happens under "never" to unreadable or newer-version files: "A". No deletion by age; they stay listed, exportable and deletable.

Later the same day the owner answered four more questions, again one at a time. Each answer was literally "A" (the last one "A."). The text before each answer says what was asked, the text after it describes the option he chose.

6. How long an older session can be rated: "A". As long as the chosen period still covers it. Under "never" that is every session the app can show; the rule that `day` is not later than the local day of `ratedAt` remains.
7. Whether periodic reports (#263, #854) follow the setting: "A". Yes, counted from the end of the covered period. The chosen period takes the place of the separate 12-month term for reports in choice 5(b) of #854. Effect measurements, and what a time-based purge of a source does, stay open in #854.
8. What happens for a user who declines the new consent text: "A". Nothing is removed automatically, and new writing pauses as the accepted rules say. The user may still choose a period in Settings without accepting the text, after seeing how much will be removed and confirming.
9. Whether choosing a longer period brings removed data back: "A.". Never. It applies to what is still stored, needs no extra consent question, and the app does not re-read old transcripts by itself for it.

### The setting

- There is one setting for all kinds, on the Settings page: 3, 6, 12 (the default) or 24 months, or never (answer 4).
- When the user shortens the period, the app shows how much will be removed and asks for confirmation before it removes anything.
- A notice is shown before the first clean-up, also for saved report files (answers 3 and 4).
- "Never" is a choice the user makes. Whether the screen explains it, as #879 advises, is not answered and belongs to #894. > TODO: confirm (owner: the repository owner; trigger: the build issue #894)
- Where this amendment says "the chosen period", it means this setting. "Past the period" means older than the chosen period, by the local day, as #619 counts its 12 months. Under "never" nothing is past the period.

### Retention per record kind

A delete and a withdrawal work as before. This table changes only removal by age.

| Record kind | Retention under this amendment | Period counts from |
|---|---|---|
| Metric contribution (ADR-0008), with the agent, skill and plugin names stored beside it | The chosen period. For history stored under the released "no time limit" text, removal by age starts only after the user accepts the new text (answer 1), or after a user who declined it chooses a period himself (answer 8). The ADR-0008 amendment of #879 records this | The row's `day` (see "Settled from earlier decisions and the code") |
| Per-prompt records (`prompt-records`) | The chosen period | As built under #619 |
| Per-session records | Follow the contributions. Still not stored: no consent kind covers them | As the contributions |
| Repository | Follows the setting through its records: it is removed when no record of any kind is left for it, and as before when the user removes it or withdraws consent | It has no date of its own |
| User-entered: effort ratings | The chosen period | The session's `day` (#619, decision 15) |
| User-entered: findings and recommendation states | The chosen period, or until the user deletes them, whichever comes first | > TODO: confirm (owner: the repository owner; trigger: the issue that stores the first of these) |
| User-entered: reports | The chosen period, or until the user deletes them | The end of the covered period (answer 2) |
| User-entered: thresholds and dismissed items | Outside the setting: until the user deletes them | Not applicable |
| Consent | Outside the setting: as before, so the app never deletes `consents.json` for its age | Not applicable |
| Derived records | Removed with their sources, so they follow the sources' retention. Stored corrections and periodic reports have their own rows below; effect measurements are open in #854 | As their sources |
| Stored corrections (`correction-labels`) | The chosen period (#621) | The `day` of the judged message (#621) |
| The counts of #621 (`start-of-session-counts`, `parallel-sessions`) | The chosen period (#621) | Their `day` |
| Periodic reports (#263) | The chosen period (answer 7) | The end of the covered period |
| Effect measurements (#262) | Open in #854 | Open in #854 |
| Machine: disk scan results | Outside the period: the latest scan only, also under "never" | Not applicable |
| Machine: alert incidents and snooze state | Outside the period: 90 days after the incident ends, also under "never" | The end of the incident |
| Machine: cleanup audit log | The chosen period | The time of the entry, as before |
| Build and test outcomes (`build-test-outcomes`) | The chosen period | As built under #619 |
| Renamed-aside database copy | Outside the period: deleted at the next daily purge, also under "never" | When it was renamed aside |
| Unreadable or newer-version files | The chosen period, by the rules of #619. Under "never": no deletion by age; they stay listed, exportable and deletable (answer 5) | As #619 |
| Notices | Outside the setting: the rule of #619 stays, removed once the file is gone and the notice is acknowledged, or 12 months after it was recorded | When it was recorded |
| Salts and keys | Outside the setting: their own rules stay | Not applicable |
| Saved report files (the session reports the app writes today, in `reports/`) | The chosen period (answer 3) | Creation |
| App logs and settings | Outside the setting (answer 3) | Not applicable |

What is stored under the four kinds of #872 follows the setting; those kinds still have no store of their own.

For unreadable or newer-version files under a set period, the #619 rules apply with the chosen period in the place of 12 months: a month file is deleted once the first day of its month is past the period, and in a newer-version month file the expired lines the app can date are removed. A database whose ratings the app cannot date is covered below.

### Settled from earlier decisions and the code

The owner did not answer these. The agent that drafted this amendment read the answer from what already exists. They are not the owner's decisions, and he can object before the pull request of this amendment is merged.

- **Usage-history rows count from their `day`.** It is the only date a stored row has: ADR-0008 gives each row a `day` and says that no row carries a write time. `ContributionRecord` in the code has no other date. Name rows follow the metric rows.
- **A ratings database the app cannot date** still counts as past retention under every set period. Decision 16 of #619 says so without tying it to a number of months. Under "never" nothing is past the period, and answer 5 says that such files are not deleted by age.
- **A grant after a withdrawal still back-fills, within the chosen period.** #543 decision 7 has a grant of `usage-history` after its withdrawal back-fill everything still on disk, and #619 decision 4 lets data come back only after a withdrawal and a new grant. So records that a shorter period removed can come back that way. Accepting a new consent text without a withdrawal restores nothing removed by age, as the #562 amendments decide that a new text after a Clear brings back nothing.
- **A report the user writes at the end of a session** counts from the end of that session: for reports the period counts from the end of the covered period (answer 2), and the period such a report covers is its session.
- **What a consent text says about retention.** A consent text written from now on does not present one fixed period. It says that the user sets how long data is kept, and names the choices (3, 6, 12 or 24 months, or never) and the default of 12 months. Answer 4 gives those choices and that default, and decision 4 of #543 requires every claim in a consent text to be true, so a text cannot state one period as the only one.

No earlier decision or code gives the date that findings and recommendation states count from, so the table keeps that open.

### Rating, reports and a longer period

- A session can be rated as long as the chosen period still covers its `day` (answer 6). So the rule of #619 that a session older than 12 months cannot be rated follows the setting. Under "never" every session the app can show can be rated, and only the rule that `day` is not later than the local day of `ratedAt` remains.
- Periodic reports follow the chosen period, counted from the end of the covered period (answer 7). This takes the place of the separate 12-month term that choice 5(b) of #854 recommends for reports. The retention of effect measurements, and whether a time-based purge of a source removes a report or a measurement, stay open in #854. "Saved report files" (answer 3) are the session report files the app writes today, which count from creation.
- A longer period brings no removed data back (answer 9). It adds no older records that are not stored, whether they were removed or never stored. It applies to what is still stored and needs no extra consent question. The app does not re-read old transcripts by itself for it. The accepted back-fill rules (item 5, and "Back-fill on first run" in ADR-0008) would by themselves read a transcript that is still on disk and add the older records that now fall inside the longer period. A longer period does not do that. How the build keeps them out is not designed here; #894 does that.

### Consent texts

- No released text states a period (checked in `ConsentTexts.cs`), so no data is stored today under a text that states one. The released texts of `usage-history` and `agent-names` say that there is no time limit. Changing them is a material change (M4, amendment of #611): a new `textVersion`, a new question and a new AI-assisted review. Until the user accepts the new text, or chooses a period himself after declining it, the history stored under the old one is not removed by age.
- A declined new text is handled by the accepted rules: writing pauses, the stored data stays and nothing is deleted automatically (#543, decision 6; the ADR-0008 amendment of #544), trends stay shown and the app shows that the earlier permission still applies, with withdraw in the same place (#596, F6), and that message has to exist before version 2 of either released text ships (#654, decision 5). No clean-up starts by itself (answers 1 and 8).
- A user who declined may still choose a period in Settings, without accepting the text. The app first shows how much will be removed and asks for confirmation; after that the chosen period applies, also to the history stored under the old text (answer 8). Without such a choice nothing is removed by age.
- Data and names that are stored while no permission is on record keep the rule of the #654 amendment, decision 4: no period ends it. That rule covers the usage history and the names only. For `prompt-records`, `effort-ratings` and `build-test-outcomes` the purge keeps running with the chosen period, also without a consent record (#619, "so retention never stops").
- Dismissed items stay outside the setting (answer 2). No store or fields for them exist yet. A recommendation can be about a repository (#262), so a dismissed item may keep which repository it was about. If it keeps a repository name, or keeps the repository record of item 4 in place, that name stays with no end date, which storage limitation speaks against. Whether a dismissed recommendation state counts as a dismissed item here is open too. > TODO: confirm (owner: the repository owner; trigger: the build issue #894, or #262, the issue that first stores dismissed items, whichever comes first)

### What this changes

- **Privacy options, "Retention and 'delete my data'"** and **item 4**: keep-forever was rejected for everything except the metric contributions. Now every kind that follows the setting can be kept forever, by the user's choice, and the metric contributions get a period by default.
- **Item 4, the record table**: "the user cannot change the numbers" and the Retention column are replaced by the table above. Item 6, "Retention in the table is enforced by a purge", stays, with this table.
- **Amendment of #543**: where it quotes "12 months, then removed; the metric contribution rows stay until cleared" for `prompt-records` and "until the user deletes it" for `effort-ratings`, the table above applies.
- **Amendment of #619**: decision 6 ("A fixed 12 months ... with no setting and no screen"); in decision 14, "Nothing is kept longer than 12 months, and there is no exception to decision 6" (the next-day deletion of a renamed-aside copy stays); decision 16 and "A file the app cannot write", where "the automatic 12-month purge" and "past retention" now follow the chosen period; "Kept 12 months" in "Per kind"; "a `day` already past retention, so a session whose first prompt is older than 12 months cannot be rated" and "Ratings are purged 12 months after `day`"; the unreadable month file "kept no longer than 12 months"; and "The purge keeps nothing more than about a day past 12 months", which now reads as past the chosen period. The 12 months for notices stays.
- **Item 5 (back-fill)** and "Back-fill on first run" of ADR-0008: a longer period adds no older records that are not stored, whether removed or never stored (answer 9). Only a grant after a withdrawal back-fills as before, within the chosen period (see "Settled from earlier decisions and the code").
- **Amendment of #872**: "a retention for any of the four kinds" is no longer left to a later amendment; the setting applies.
- **Amendment of #621**: "Its amendment is not merged, so this amendment sets no period of its own and no period is in force for these three kinds", with its TODO, ends when this amendment is merged.
- **ADR-0008**: its own amendment of #879 changes its retention policy. **ADR-0032** points to "the 12 months of ADR-0021" for the cleanup audit log; that now reads as the chosen period, and its text is not edited here.
- **`docs/metrics.md`** is updated in the same pull request.

### Consequences of the amendment

- The user decides how long their own history is kept, and can keep it as long as they want.
- With the default, history older than 12 months that is kept today is removed once the user accepts the new text, after a notice. Trends older than the period are then gone.
- With "never", data is kept with no end date. That is the user's choice; whether it meets storage limitation was not examined by a person. Owner: the repository owner. Trigger: a review by a privacy officer or lawyer.
- A purge by age only holds if back-fill does not store again what is past the period, so #894 has to build it that way.
- In the code, notice expiry uses the same 12-month cutoff as the data (`InsightsNotices.RemoveExpired` calls `InsightsRetention.Cutoff`). Notices are outside the setting, so the build must give them their own fixed 12 months. Owner: whoever implements #894. Trigger: that pull request.
- #894 builds the setting, the confirmation, the notice and the purge of each kind, and brings the hosted purge, the stores still to be built and the consent texts in line. Owner: whoever implements #894. Trigger: the merge of this amendment.
- The questions of #879 that stay open are the TODOs above. Owner: the repository owner. Trigger: as each names.

## Amendment 2027-01-01: a consent record that cannot be used is kept, and an unsaved withdrawal stops storing (#924)

### What changes

- Only a consent record that was read and cannot be parsed, or has an invalid form, is put aside. Its new answer is saved as before. A known kind whose `answers` is not a list is invalid.
- A record that cannot be opened (an I/O or access error, after one retry) or that has a higher schema version is left as it is. No answer is saved, no consent question is asked, and nothing new is stored. The screens say which of the two it is.
- A Clear stays available for such a record and does not withdraw the permission.
- A withdrawal stops storing before it is saved. While it is not saved, the stop lasts until the app restarts, or until a withdrawal or a new permission of that kind is saved. A stop for the usage history covers the names. Trends does not use the stored data of a stopped kind.

### Passages this changes

- Decision 5 of the amendment of #543: there is no consent question while the record cannot be opened or is from a newer version.
- Decisions 1, 2 and 5 of the amendment of #711: in those two cases the notice offers no removal and no new permission, and names Clear.

### Limits

- The stop is kept in memory. After a restart, an update or a logon, storing goes on when the record still says that permission was given.
- A permission in a record from a newer version counts again after an update, also when a withdrawal was tried in the meantime. The app says so in the notice for a withdrawal that a newer record blocks, for the history and for names: "After the update your earlier permission counts again, and storing goes on until you withdraw again." (owner's answer, 2027-01-01).
- A lasting solution for a withdrawal that cannot be saved belongs to the decision for #914 and #915.
