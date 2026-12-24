AI-assisted review, not a privacy officer or lawyer.

Date: 2026-12-24.

Performed by a fresh MSDC planner agent (model: Claude Opus 5.6), orchestrated by a local agent (model: Claude Sonnet 5.6).

This is not legal advice.

Reviewed commit: `749df317f21671a36725fd68e7575cc8e15839ca`.

# Consent texts, verbatim

Generated from commit 749df317f21671a36725fd68e7575cc8e15839ca by running the text builders of that commit (not copied by hand). Each block is `ConsentText.Full`: the first layer (the prompt) followed by the "More information" layer.

Count: 24 texts generated; source: 2 history entries x 6 variants x 2 forms = 24. Text pins matched: 24/24. Own-sessions blocks: 1 (pins matched 1). Status messages: 8 (pins matched 8).

Source lines in `apps/backend/src/Application/Snapshots/ConsentTexts.cs`: usage-history builder 161-197; agent-names builder 199-225; own-sessions block 129-140; constants 95-98; Parts, Prompt and Full (labels and joining) 63-82; Where 231-252; NotGranted 254-256; SwitchOff 258-260; CommonSections 266-311.

## Index

| # | kind | version.revision | variant | form | SHA-256 | equals repository pin |
|---|---|---|---|---|---|---|
| 1 | usage-history | 1.1 | DefaultFolder | normal | `eccfbe02731eec7ad9fe934454b8d35e0c51db47be11f18a4b15e3c9eca481f3` | yes |
| 2 | usage-history | 1.1 | DefaultFolder | stored-data | `f69f4bfc5b03f8fa77238d546fa58dc1aaaa749c5056d36e8d0802f1a1e08092` | yes |
| 3 | usage-history | 1.1 | ConfiguredFolder | normal | `f6911aae754ba72ee0e3a5db94b39c346e4f3983dd9daa397bcfd68f50cc9f16` | yes |
| 4 | usage-history | 1.1 | ConfiguredFolder | stored-data | `1eabc3f433380f7c30cf395853ee343ea0a6568f4a276340ea62468a3bb82127` | yes |
| 5 | usage-history | 1.1 | SynchronisedFolder | normal | `6be49a3301d78ccc05a826b48052b93ebd69c00128a48c5457f1c40df057b688` | yes |
| 6 | usage-history | 1.1 | SynchronisedFolder | stored-data | `c2d21de946db5c3bdf45fd0b8549174d97ff4b37043710ca71a14a269c284831` | yes |
| 7 | usage-history | 1.1 | SynchronisedDefaultFolder | normal | `225609b563f9090b7bd07bbdd6a2ceb90f9cdac48e756f04f4e5a80582c3c4a0` | yes |
| 8 | usage-history | 1.1 | SynchronisedDefaultFolder | stored-data | `f10e3c7f667a66a38fefcf45fdd80c0064fbf152046f940db9218d265df5a845` | yes |
| 9 | usage-history | 1.1 | NetworkFolder | normal | `685e3f011323835533ee88aefabfbccf3783e460b1a61bd1d350530c966919fa` | yes |
| 10 | usage-history | 1.1 | NetworkFolder | stored-data | `beb874e410234ce8af926a7c65e0037da018dc950fe4ec884043dd35247cc720` | yes |
| 11 | usage-history | 1.1 | NetworkDefaultFolder | normal | `ccf95dfd16ed0872484cb365d41972f7b3f7c326e94278bf537c0a6f3b1e3319` | yes |
| 12 | usage-history | 1.1 | NetworkDefaultFolder | stored-data | `545861dca5069438f665fd6acf3ca7e898fa276c7fb63e35cace382d3c3ee89c` | yes |
| 13 | agent-names | 1.1 | DefaultFolder | normal | `398b09ec3eae1c24b85f376bc2643186822d932654ed4003dd4bcfe4bc6a9ef6` | yes |
| 14 | agent-names | 1.1 | DefaultFolder | stored-data | `7c785ad274690d3387988df963c239415aed8ce093d6a1e634f275387eb21aa2` | yes |
| 15 | agent-names | 1.1 | ConfiguredFolder | normal | `ef34eaccc7c42ad9a347cfbea94fb14816305d3384fdd27e474ee7b3aba67df5` | yes |
| 16 | agent-names | 1.1 | ConfiguredFolder | stored-data | `0891586d65fa1efac7bc6bc8e2b1deb200e461b25104ed1e18846f180780daa4` | yes |
| 17 | agent-names | 1.1 | SynchronisedFolder | normal | `9b7b73c6b55f70fcf0e544d818495f8556f5140a1db643ec535c6c8a14d142db` | yes |
| 18 | agent-names | 1.1 | SynchronisedFolder | stored-data | `1eb8e5c1e357b158af6670c7d3bf80c7ae37463d72dc04e8e108e819867f63d3` | yes |
| 19 | agent-names | 1.1 | SynchronisedDefaultFolder | normal | `aefe1e729083ec0b6ee6e9ac7cfeb211166e64826748d74b59a8bfca49a0db1d` | yes |
| 20 | agent-names | 1.1 | SynchronisedDefaultFolder | stored-data | `32ca13e1a26d64b1c7714831a52f57d0bfc0b90ec0d4e7f0c56be64b1b0ace8b` | yes |
| 21 | agent-names | 1.1 | NetworkFolder | normal | `26a39d962a6e3aa4a42b058b8fbb10fa4fb923e2fcf6d209223c3e59d164d47b` | yes |
| 22 | agent-names | 1.1 | NetworkFolder | stored-data | `68e61cbb3654d1720217afb59d076d81d463310aab871d97d506b2628c2292e4` | yes |
| 23 | agent-names | 1.1 | NetworkDefaultFolder | normal | `05cb2474114ab36e3db1fd1ab4e9098a9f1508fdbedff3f02b429cea9ef8f2fd` | yes |
| 24 | agent-names | 1.1 | NetworkDefaultFolder | stored-data | `1f824c089a52556383822e2338530064587e8ac961db425332b863513d9f9435` | yes |

## 1. usage-history, DefaultFolder, normal

- Kind: usage-history; version 1, revision 1; variant: DefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `eccfbe02731eec7ad9fe934454b8d35e0c51db47be11f18a4b15e3c9eca481f3`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in your own user folder. Session Insights sends it to nobody and shares it with nobody. Its makers do not receive it and have no online storage for it.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 2. usage-history, DefaultFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: DefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `f69f4bfc5b03f8fa77238d546fa58dc1aaaa749c5056d36e8d0802f1a1e08092`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in your own user folder. Session Insights sends it to nobody and shares it with nobody. Its makers do not receive it and have no online storage for it.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 3. usage-history, ConfiguredFolder, normal

- Kind: usage-history; version 1, revision 1; variant: ConfiguredFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `f6911aae754ba72ee0e3a5db94b39c346e4f3983dd9daa397bcfd68f50cc9f16`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in the folder you configured. Session Insights sends it to nobody and shares it with nobody. Its makers do not receive it and have no online storage for it. If another program copies or shares that folder, the files also go where that program sends them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 4. usage-history, ConfiguredFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: ConfiguredFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `1eabc3f433380f7c30cf395853ee343ea0a6568f4a276340ea62468a3bb82127`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in the folder you configured. Session Insights sends it to nobody and shares it with nobody. Its makers do not receive it and have no online storage for it. If another program copies or shares that folder, the files also go where that program sends them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 5. usage-history, SynchronisedFolder, normal

- Kind: usage-history; version 1, revision 1; variant: SynchronisedFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `6be49a3301d78ccc05a826b48052b93ebd69c00128a48c5457f1c40df057b688`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in the folder you configured. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 6. usage-history, SynchronisedFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: SynchronisedFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `c2d21de946db5c3bdf45fd0b8549174d97ff4b37043710ca71a14a269c284831`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in the folder you configured. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 7. usage-history, SynchronisedDefaultFolder, normal

- Kind: usage-history; version 1, revision 1; variant: SynchronisedDefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `225609b563f9090b7bd07bbdd6a2ceb90f9cdac48e756f04f4e5a80582c3c4a0`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in your own user folder. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 8. usage-history, SynchronisedDefaultFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: SynchronisedDefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `f10e3c7f667a66a38fefcf45fdd80c0064fbf152046f940db9218d265df5a845`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept on your computer, in your own user folder. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 9. usage-history, NetworkFolder, normal

- Kind: usage-history; version 1, revision 1; variant: NetworkFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `685e3f011323835533ee88aefabfbccf3783e460b1a61bd1d350530c966919fa`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept in the folder you configured. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 10. usage-history, NetworkFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: NetworkFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `beb874e410234ce8af926a7c65e0037da018dc950fe4ec884043dd35247cc720`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept in the folder you configured. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 11. usage-history, NetworkDefaultFolder, normal

- Kind: usage-history; version 1, revision 1; variant: NetworkDefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `ccf95dfd16ed0872484cb365d41972f7b3f7c326e94278bf537c0a6f3b1e3319`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept in your own user folder. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No usage history is stored; only your answer is recorded.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 12. usage-history, NetworkDefaultFolder, stored-data

- Kind: usage-history; version 1, revision 1; variant: NetworkDefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 161-197; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `545861dca5069438f665fd6acf3ca7e898fa276c7fb63e35cace382d3c3ee89c`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep your usage history

Version 1

Session Insights asks for your permission to keep figures about your own usage. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, for each session, transcript file, day and model: tokens by type, costs as Copilot CLI reports them, turns, tool calls and failures, hook runs and failures, permission denials, how often skills and subagents ran, whether a harness plugin was in use on that day for that model and its version, and the version of the CLI. For Copilot CLI it also holds totals for each session. A session is stored with its id and a project as a code, not as its folder name or path. It never holds prompts, answers, file contents or paths. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: It is kept in your own user folder. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show how your own usage changes over time on the Trends page. That page does not show every figure that is kept; More information says which. Session Insights does not use it to score or evaluate you.

The consequence of granting it: The Trends page shows your figures per week. They stay there when Claude Code or Copilot CLI removes old transcripts.

The consequence of not granting it: The rest of the app works fully, and the Trends page shows no history. No new usage history is stored; only your answer is recorded. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored history in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

Switching it off also withdraws your consent to keep the names of agents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), turns (yours, the assistant's and those of subagents), tool calls and failures, skill and subagent runs, hook runs and failures, permission denials, premium requests, whether the harness plugin was in use and its version, and the version of the CLI. For each Copilot CLI session: the totals of tokens and requests for each model, and of premium requests and usage units, that Copilot CLI reports. Technical fields keep a row from being counted twice, and say which format a row has, whether the transcript was read completely, whether a cost was reported, and which key made the project's code. For Claude Code, no costs are kept. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, skills and subagents, and harness use. The other figures are kept too. No page shows their stored history in this version; they are in the copy you can save.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored figures and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says which CLI each folder that Session Insights asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. The key that makes those codes stays too. The record and that key are deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 13. agent-names, DefaultFolder, normal

- Kind: agent-names; version 1, revision 1; variant: DefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `398b09ec3eae1c24b85f376bc2643186822d932654ed4003dd4bcfe4bc6a9ef6`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in your own user folder. Session Insights sends these names to nobody and shares them with nobody. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 14. agent-names, DefaultFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: DefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `7c785ad274690d3387988df963c239415aed8ce093d6a1e634f275387eb21aa2`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in your own user folder. Session Insights sends these names to nobody and shares them with nobody. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 15. agent-names, ConfiguredFolder, normal

- Kind: agent-names; version 1, revision 1; variant: ConfiguredFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `ef34eaccc7c42ad9a347cfbea94fb14816305d3384fdd27e474ee7b3aba67df5`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in the folder you configured. Session Insights sends these names to nobody and shares them with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 16. agent-names, ConfiguredFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: ConfiguredFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `0891586d65fa1efac7bc6bc8e2b1deb200e461b25104ed1e18846f180780daa4`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in the folder you configured. Session Insights sends these names to nobody and shares them with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 17. agent-names, SynchronisedFolder, normal

- Kind: agent-names; version 1, revision 1; variant: SynchronisedFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `9b7b73c6b55f70fcf0e544d818495f8556f5140a1db643ec535c6c8a14d142db`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in the folder you configured. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 18. agent-names, SynchronisedFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: SynchronisedFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `1eb8e5c1e357b158af6670c7d3bf80c7ae37463d72dc04e8e108e819867f63d3`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in the folder you configured. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 19. agent-names, SynchronisedDefaultFolder, normal

- Kind: agent-names; version 1, revision 1; variant: SynchronisedDefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `aefe1e729083ec0b6ee6e9ac7cfeb211166e64826748d74b59a8bfca49a0db1d`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in your own user folder. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 20. agent-names, SynchronisedDefaultFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: SynchronisedDefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `32ca13e1a26d64b1c7714831a52f57d0bfc0b90ec0d4e7f0c56be64b1b0ace8b`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept on your computer, in your own user folder. That folder looks synchronised. If a sync client manages it, that client copies the files in it to its cloud. Session Insights sends none of these files. Its makers do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names on your computer in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. On a computer that your employer or someone else manages, administrators and backup tools can usually read them. Whoever can open or manage the sync account can usually read the copies there.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 21. agent-names, NetworkFolder, normal

- Kind: agent-names; version 1, revision 1; variant: NetworkFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `26a39d962a6e3aa4a42b058b8fbb10fa4fb923e2fcf6d209223c3e59d164d47b`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept in the folder you configured. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 22. agent-names, NetworkFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: NetworkFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `68e61cbb3654d1720217afb59d076d81d463310aab871d97d506b2628c2292e4`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept in the folder you configured. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 23. agent-names, NetworkDefaultFolder, normal

- Kind: agent-names; version 1, revision 1; variant: NetworkDefaultFolder; form: normal
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `05cb2474114ab36e3db1fd1ab4e9098a9f1508fdbedff3f02b429cea9ef8f2fd`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept in your own user folder. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## 24. agent-names, NetworkDefaultFolder, stored-data

- Kind: agent-names; version 1, revision 1; variant: NetworkDefaultFolder; form: stored-data
- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, builder lines 199-225; shared parts: see "Source lines" above
- SHA-256 (UTF-8, LF, of the block below without a trailing newline): `1f824c089a52556383822e2338530064587e8ac961db425332b863513d9f9435`
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Keep the names of agents, skills and plugins

Version 1

Session Insights asks for your permission to keep the names of the agents, subagents, skills and plugins you use. This is your own choice. For use at work, see "Using Session Insights at work" in the user guide.

What it covers: The names of the agents, subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, with how often each was used, stored for each session, transcript file, day and model. The names are stored exactly as written, including your own. A name that holds a personal or customer name is stored too, so do not use personal names, customer names or health, religious or similar terms in the names you choose. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you agree are included, as far back as Claude Code and Copilot CLI still keep them. If you used Clear before, More information says what is included.

Where it is kept: They are kept in your own user folder. That folder is a network location: Session Insights writes the files to the computer or device that holds it and sends them nowhere else. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive them and have no online storage for them.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

The consequence of granting it: The Trends page can name the skills, subagents and plugins in your sessions.

The consequence of not granting it: Only counts are stored, without names. No new names are stored. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can take back this permission at any time by switching it off in Settings. That deletes the stored names in that folder in one action. Session Insights does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Agents are named only as subagents in this version. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, it is removed the next time Session Insights stores usage history; while storing is paused, it stays.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save a copy of the stored names and your answers in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The people who manage the computer or device that holds that folder, and its backup tools, can usually read them.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.
```

## Own-sessions block (usage-history 1.1), including the folder-flag warning

Not part of the consent text strings above; the screen shows it with the `usage-history` text while a source folder flag is raised. The reason lines start with the code's enum name; the screen puts the CLI's name in front of the sentence (see other-texts.md for the screen code).

- File: `apps/backend/src/Application/Snapshots/ConsentTexts.cs`, lines 129-140; layout: `apps/backend/src/Application/Snapshots/OwnSessionsText.cs`
- SHA-256 (UTF-8, LF): `079c8663e043a3d600802a09fe5b65058f84280fe73ab3ec0304a12351c83c78` (equals repository pin: yes)
- Commit: 749df317f21671a36725fd68e7575cc8e15839ca

```text
Are these your own sessions?

Session Insights cannot tell that every session folder it reads is yours.

OtherOwner: The folder, or the nearest folder above it that exists, belongs to another user or group.

OwnerUnknown: The owner of the folder, or of the nearest folder above it that exists, could not be read.

NotLocal: The folder is not on a built-in (fixed) drive, or Session Insights could not open or check it.

NotFullyQualified: Session Insights cannot use the path of the folder, because it is not a full path on a drive.

The session folders Session Insights reads hold only my own sessions.

Without this confirmation, Session Insights stores no new usage history. If a session folder changes later and Session Insights cannot tell that it is yours, storing pauses until it can tell or you confirm again. The pause deletes nothing.

If you confirm, Session Insights adds to the record of your answers which CLI each folder it asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. That record and the key that makes the codes stay after you switch usage history off, until you uninstall Session Insights.
```

## Status messages (not consent texts; no version, no recorded answer)

### CannotSwitchOn

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 10-10; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `ff4569ad746a48187d0f192f7213f37e67d96d2704b1c8d8fd9802266370e42a` (equals repository pin: yes)

```text
Usage history cannot be switched on now.
```

### CannotCheck

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 13-18; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `3e6041048788ef7ba271e25a43f515b746d9ed17a77ca42c12f921b4e43df3ab` (equals repository pin: yes)

```text
Session Insights could not check a session folder that it reads, so you cannot confirm that it holds only your own sessions. It can check a folder that exists, is on a built-in (fixed) drive, not a removable or network one, can be opened, and is given as a full path that starts with a drive letter, such as C:\. CLAUDE_CONFIG_DIR, COPILOT_HOME and the configuration of Session Insights decide which folders it reads; without those, it reads the standard folders in your user folder. After a change, start Session Insights again. If your folders are already like that, changing them does not help: Session Insights then could not find your Windows user folder or could not finish the check.
```

### Paused

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 21-24; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `4a59aaa740fe6f80d784edb101f26fa3b628ee74257ceb7b22be56d421d047d0` (equals repository pin: yes)

```text
Storing usage history is paused, because Session Insights cannot tell that every session folder it reads is yours. No new figures or names are stored. The pause deletes nothing: what is stored stays, also sessions that Session Insights started itself and otherwise removes. You can still use Clear or switch usage history off.
```

### Resume

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 27-29; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `68cc7fca4b21d7b4d150c1e07ccb5a1506271bb7480083f5b708398a754c6eda` (equals repository pin: yes)

```text
To store again, read the text about usage history again and confirm your session folders. Sessions from the pause are then added as far as Claude Code and Copilot CLI still keep them, apart from usage from before a Clear.
```

### NotWhilePaused

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 32-32; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `aec61c8376b621cfd8cb1f095625ee6678f7d7aada16dcc8f5fbf28505a41ffa` (equals repository pin: yes)

```text
This does not work while storing usage history is paused.
```

### StoredWithoutRecord

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 35-36; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `444fd1a7b211ea46023fbf8bb32564d222b5822a55d59a82b4ed8dbe75c6e516` (equals repository pin: yes)

```text
Usage history is stored, but there is no record of your permission. No new usage history is stored. You can delete it with Clear.
```

### RecordLost

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 39-42; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `08ec87ce669b7d7d894169b5312eba13f4c9cfc0692cb78029804fc25e9e8ffd` (equals repository pin: yes)

```text
Session Insights still has stored usage history, but it has no record of your permission for it. The file with your answers is missing, cannot be read or holds no permission for it. No new usage history is stored and what is stored is kept until you choose.
```

### NamesRecordLost

- File: `apps/backend/src/Application/Snapshots/UsageHistoryMessages.cs`, lines 45-48; commit 749df317f21671a36725fd68e7575cc8e15839ca
- SHA-256 (UTF-8, LF): `cd4e2a5554f29f865742054c98b91fe60599e3b36f8d563e574342e84b990d8e` (equals repository pin: yes)

```text
Names of skills, agents, subagents and plugins are still stored. The file with your answers is missing, cannot be read or holds no permission for them. No new names are stored and the stored ones are kept until you choose.
```

## Reviewer questions

Read from commit 749df317f21671a36725fd68e7575cc8e15839ca. The questions come from the comments on issues #653 and #654 and from the owner. They are passed on without a suggested answer. Nothing here says that consent is sufficient or that the app complies with anything.

### Stored data and retention (from #653)

The statements about behaviour in this section and the next are those of the issue comments. They were not checked again for this bundle.

1. Turns, hook runs and failures, permission denials, premium requests, costs, usage units, requests and both version numbers are stored; no page shows their stored history. Assess this against data minimisation and the stated purpose.
2. `harnessVersion` is stored; the `usage-history` text names it and gives no separate explanation of it. Assess this against data minimisation and the stated purpose.
3. A session that the app started itself for a report or an analysis is removed the next time usage history is stored. The removal works from the sessions in the index at that moment, so a stored session whose transcript is gone before that run stays stored. Assess the texts against this behaviour.

### The export (from #653)

4. The export is one file with both kinds' data (rows, name rows and the consent record). The `usage-history` text says "a copy of the stored figures and your answers"; the `agent-names` text says "a copy of the stored names and your answers". Assess these sentences.

### Length (from #653)

5. The comment of 2026-12-22 gave these word counts for the texts at an earlier commit: prompt 412 to 461 (`usage-history`) and 376 to 423 (`agent-names`), about 194 to 246 before the rewrite; with "More information" 1001 to 1062 and 775 to 834. Assess the length and the two layers. The counts were not taken again for the review commit.

### The own-sessions confirmation (from #653)

On a `usage-history` give while a source folder flag is raised, the answer gets an optional field `folderConfirmation` with fixed labels (source, kind) and a keyed hash (HMAC-SHA256) of each confirmed folder's final path. The key is in its own file in the data root, user-only, kept by withdraw and Clear, never exported.

6. The hash is kept after a withdrawal (withdraw keeps `consents.json` and the key). Is that justified, and for how long?
7. Must the consent text, or its second layer, say that a hashed record of the confirmed folders is kept?
8. A hash of a folder owned by someone else may relate to that person. Assess this.
9. On a synchronised data root, the key file is synchronised together with the hashes. Assess this.
10. While storing is paused, the app's own report and analysis sessions that are already stored stay stored until the pause ends; Clear and withdraw stay available. Assess this against storage limitation. Does it need a sentence in the text?
11. The confirmation is recorded in its own field, not as a text variant (the owner decided this on 2026-12-22, see #654). Does that change what Article 7(1) GDPR needs?

### Sources (from #654)

12. Check WP260 rev.01 paragraph 29 and EDPB Guidelines 05/2020 paragraph 110 in the primary sources (`wp260-rev01.txt`, `edpb-05-2020.txt`) against the following sentence, which the ADR-0021 amendment of #654 is to state: EDPB 05/2020 has no explicit editorial exemption; the editorial path rests on WP260 paragraph 29 (a transparency guideline, not a consent guideline) and on the logic of EDPB 05/2020 paragraph 110. The amendment does not cite 05/2020 for the exemption.

### The Trends page

13. With a readable record without consent while stored data exists, the Trends page says "Usage history is off, so no trends are shown." Assess this text in that state. (Code: `apps/frontend/src/features/trends/components/TrendsView.tsx`, lines 173-178; `apps/frontend/src/features/trends/figures.ts`, `pageState`; `apps/backend/src/Application/Snapshots/Consent.cs`, `StateOf`.)
