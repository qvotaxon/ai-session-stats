# Consent texts `usage-history` v1 and `agent-names` v1

> **AI-assisted wording, not legal advice.** An AI agent wrote these texts (#634). This page is not the review of #653 (F1), and it makes no statement that consent is enough or that the app meets any law.

This page is rendered from the code, and shows the code of the same commit as this file: the test `ConsentTextAppendix_EqualsTheCode` fails when the two differ. The consent prompt and the Usage history card in Settings show these texts (#555).

Contents: the 24 consent texts (2 kinds, 6 variants, 2 forms), each with the prompt and the "More information" layer; the own-sessions block; and the status messages.

## `usage-history`, version 1, revision 1

### `usage-history`: DefaultFolder, Normal

Shown when the data is in the default folder, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: DefaultFolder, StoredData

Shown when the data is in the default folder, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: ConfiguredFolder, Normal

Shown when the data is in a configured folder, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: ConfiguredFolder, StoredData

Shown when the data is in a configured folder, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: SynchronisedFolder, Normal

Shown when the data is in a configured folder that looks synchronised, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: SynchronisedFolder, StoredData

Shown when the data is in a configured folder that looks synchronised, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: SynchronisedDefaultFolder, Normal

Shown when the data is in the default folder and that folder looks synchronised, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: SynchronisedDefaultFolder, StoredData

Shown when the data is in the default folder and that folder looks synchronised, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: NetworkFolder, Normal

Shown when the data is in a configured folder on a network location, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: NetworkFolder, StoredData

Shown when the data is in a configured folder on a network location, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: NetworkDefaultFolder, Normal

Shown when the data is in the default folder and that folder is on a network location, and no data of this kind is stored yet.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No usage history is kept, only your answer.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `usage-history`: NetworkDefaultFolder, StoredData

Shown when the data is in the default folder and that folder is on a network location, and data of this kind is already stored.

---

Keep your usage history

Version 1

If you say yes, your usage history is kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, your prompts included, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep figures about your own usage. This is your own choice.

What it covers: Numbers from your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept for each session, transcript file, day and model: tokens by type, tool calls and failures, recorded hook runs and failures, how often skills and subagents ran, and whether a harness plugin was in use. For Copilot CLI, also which models a session used. A session is kept with its id. Its project is kept as a code, not as a folder name or path. The usage history never holds prompts, answers, file contents or paths. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. It is kept until you clear it, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page how your own usage changes over time, and how many hook runs and failures in your setup were recorded each week. Session Insights does not use it to score or evaluate you.

If you say yes: The Trends page shows your figures per week, also after Claude Code or Copilot CLI removes old transcripts.

If you say no: The Trends page shows no history. The rest of the app works fully. No new usage history is kept, only your answer. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored history in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the figures before that.

Switching it off also takes back your permission to keep the names of subagents, skills and plugins, and deletes those names.

More information

Everything that is kept: For each session, transcript file, day and model: the CLI, the session id, the project as a code, the day, the model name, the tokens (input, output, cache read, cache write and reasoning), tool calls and failures, skill and subagent runs, hook runs and failures, and whether the harness plugin was in use. For each Copilot CLI session: which models it used, without figures. Technical fields keep a row from being counted twice, and say which format a row has and which key made the project's code. If you use Clear, the time of that Clear is kept. A record of your answers is kept too; "What stays after deleting" says what it holds.

What the Trends page shows: Tokens by type, models, sessions, tool calls and failures, recorded hook runs and failures, skills and subagents, and harness use. A hook is a command that Claude Code or Copilot CLI runs by itself at a set moment, because your setup or a plugin asks for it. A failed run is one that the CLI recorded as unsuccessful. For Claude Code that includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn. How often a hook blocked an action or stopped the turn is not kept as a separate figure.

The harness plugin: A plugin that adds instructions and checks to Claude Code or Copilot CLI. Session Insights looks for the plugin named in its configuration, which is msdc-harness by default.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text. The keys that make the codes are stored with the files, so whoever can read the files can check whether a code belongs to a folder they know.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. If you confirmed that session folders hold only your own sessions, it also says that you did, and when. While usage history is on, it holds for each folder that Session Insights asked about which CLI it belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these figures only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

## `agent-names`, version 1, revision 1

### `agent-names`: DefaultFolder, Normal

Shown when the data is in the default folder, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: DefaultFolder, StoredData

Shown when the data is in the default folder, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights. If another program copies files from that folder, they also go where that program sends them.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: ConfiguredFolder, Normal

Shown when the data is in a configured folder, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: ConfiguredFolder, StoredData

Shown when the data is in a configured folder, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights shares the files with nobody. Its makers do not receive them and have no online storage for them. If another program copies or shares that folder, the files also go where that program sends them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: SynchronisedFolder, Normal

Shown when the data is in a configured folder that looks synchronised, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: SynchronisedFolder, StoredData

Shown when the data is in a configured folder that looks synchronised, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: SynchronisedDefaultFolder, Normal

Shown when the data is in the default folder and that folder looks synchronised, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: SynchronisedDefaultFolder, StoredData

Shown when the data is in the default folder and that folder looks synchronised, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in local files on your computer, in a folder that looks synchronised. If a sync client manages it, that client copies these files to its cloud. Session Insights itself never sends your sessions or these files anywhere. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. The makers of Session Insights do not receive the files and have no online storage for them. If your employer or someone else manages your computer, administrators and backup tools can usually read the files. Whoever can open or manage the sync account can usually read the copies there.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays on your computer until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names on your computer in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: NetworkFolder, Normal

Shown when the data is in a configured folder on a network location, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: NetworkFolder, StoredData

Shown when the data is in a configured folder on a network location, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In the folder you configured. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: Session Insights uses the folder in its configuration.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again. Uninstalling Session Insights deletes its own files in the folder you configured, not the folder itself or other files in it. If it cannot delete a file, it says which one.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays. Uninstalling Session Insights deletes both, unless it cannot reach the folder or delete a file. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: NetworkDefaultFolder, Normal

Shown when the data is in the default folder and that folder is on a network location, and no data of this kind is stored yet.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no. Switching this off later deletes the names. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

### `agent-names`: NetworkDefaultFolder, StoredData

Shown when the data is in the default folder and that folder is on a network location, and data of this kind is already stored.

---

Keep the names of subagents, skills and plugins

Version 1

If you say yes, these names are kept in files in a folder on a network location. Session Insights itself never sends your sessions anywhere, and sends these files nowhere else. It hands session data, which includes your prompts and can include these names, to your own AI tool only when you start a report or analysis. That tool then sends it to the AI service it is set up to use.

Session Insights asks for your permission to keep the names of the subagents, skills and plugins you use. This is your own choice.

What it covers: The names of the subagents, skills and plugins that appear in your own Claude Code and Copilot CLI transcripts, the files in which those tools save your sessions. They are kept with how often each was used, for each session, transcript file, day and model. Names are kept exactly as written, including names you made up yourself. A name that holds a person's or a customer's name is kept too. Think about whether you want that, and whether your employer is fine with it. If not, say no; if names are already kept, delete them in Settings. Do not use health, religious or similar terms in the names you choose. Names already in your transcripts are kept too. If one holds such a term, it is better to say no; if names are already kept, delete them in Settings. Besides the names, no prompts, answers, file contents or paths are kept. Sessions from before you say yes count too, as far back as Claude Code and Copilot CLI still have them. If you used Clear before, More information says what is included.

Where it is kept: In your own user folder. Session Insights writes the files to the computer or device that holds that folder. If another program, such as a sync client, copies files from that folder, they also go where that program sends them. The makers of Session Insights do not receive the files and have no online storage for them. The people who manage that computer or device, and its backup tools, can usually read the files.

How long it is kept: There is no time limit. The names are kept until you clear your usage history, switch this off or uninstall Session Insights.

What it is used for: To show on the Trends page which skills, subagents and plugins you use. Session Insights does not use the names to score or evaluate you.

If you say yes: The Trends page can show the names of the skills, subagents and plugins in your sessions.

If you say no: Only counts are kept, without names. No new names are kept. What is already stored stays in that folder until you delete it in Settings.

Switching it off: You can change your mind at any time: switch it off in Settings. That takes back your permission and deletes the stored names in that folder in one step. It does not delete copies you saved, backups, or copies that another program or a sync client made. A record of your answers is kept. Taking back your permission does not change what was done with the names before that.

This works only while usage history is on. Switching usage history off also switches this off and deletes the names.

More information

Everything that is kept: The CLI, whether it is a skill, a subagent or a plugin, the name, and how often it was used, linked to the figures of that session, transcript file, day and model. Plugins are listed by name for Copilot CLI only. The name of a skill or subagent can itself hold the name of a plugin or a folder, because it is stored as the CLI writes it. When a CLI records no name, "unknown" is stored. A record of your answers is kept too; "What stays after deleting" says what it holds.

Which sessions are included: If you used Clear, usage from before that Clear is not stored again, unless you switched usage history off after it: then everything that the transcripts still hold is stored again. Sessions that Session Insights itself starts to make a report or an analysis are not included. If one was stored, Session Insights removes it once it recognises it, the next time it stores usage history; while storing is paused, it stays. One whose transcript was gone before Session Insights could remove it can stay too.

Where it is kept: The user folder is that of the Windows account that runs Session Insights.

How long it is kept: Nothing is deleted because of its age. Figures can change when Session Insights reads a transcript again.

Save a copy: You can save one file with the stored figures, the stored names if there are any, and your answers, in Settings. Session Insights does not delete that copy.

Who can read the files: The files are plain readable text.

Use at work: Session Insights is for your own voluntary use, on your own sessions. It has no view for a manager or a team. If an employer deploys it, or reads the files it stores or a copy you saved, the employer does its own processing of personal data. That is the employer's responsibility.

What stays after deleting: Copies you saved, backups, and copies that another program or a sync client made. The record of your answers also stays: what you answered, when, on which screen and which text you saw. It is deleted when you uninstall Session Insights. The list of the ids of the sessions that Session Insights started itself also stays, until you uninstall Session Insights. After a Clear, the time of that Clear stays, so that what you cleared is not stored again, and so does the key that turns a project into its code.

Why Session Insights asks: Session Insights keeps these names only after you give your permission. That permission is meant as consent under Article 6(1)(a) of the GDPR. This text does not say whether consent is enough.

---

## Own-sessions block of `usage-history`, version 1, revision 1

Shown with that text, apart from "Keep", only while a session folder raises a flag. It is not part of the texts above. The confirmation is unticked. A reason is shown only for a folder it applies to; the word before its colon is the name of the case in the code and is not shown. The reasons `NotLocal` and `NotFullyQualified` mean the folder cannot be confirmed: they are shown with the `CannotCheck` message instead, and never with this block.

---

Are these your own sessions?

Session Insights cannot tell that every session folder it reads is yours.

OtherOwner: The folder, or the nearest folder above it that exists, belongs to another user or group.

OwnerUnknown: The owner of the folder, or of the nearest folder above it that exists, could not be read.

NotLocal: The folder is not on a built-in (fixed) drive, or Session Insights could not open or check it.

NotFullyQualified: Session Insights cannot use the path of the folder, because it is not a full path on a drive.

The session folders Session Insights reads hold only my own sessions.

Without this confirmation, Session Insights stores no new usage history. If a session folder changes later and Session Insights cannot tell that it is yours, storing pauses until it can tell or you confirm again. The pause deletes nothing.

If you confirm, Session Insights adds to the record of your answers which CLI each folder it asked about belongs to, why it asked, and a code made from the folder's location, not the location itself. Switching usage history off deletes those details and the key that makes the codes. The record then still says that you confirmed, and when.

---

## Status messages

They are not consent texts: no answer is recorded for them and they have no version.

### `CannotSwitchOn`

Shown when a flag is raised, a folder cannot be confirmed and the state is not given.

---

Usage history cannot be switched on now.

---

### `CannotCheck`

Shown when a flag is raised and a folder cannot be confirmed, in any state; no confirmation box is shown.

---

Session Insights could not check a session folder that it reads, so you cannot confirm that it holds only your own sessions. It can check a folder that exists, is on a built-in (fixed) drive, not a removable or network one, can be opened, and is given as a full path that starts with a drive letter, such as C:\. CLAUDE_CONFIG_DIR, COPILOT_HOME and the configuration of Session Insights decide which folders it reads; without those, it reads the standard folders in your user folder. After a change, start Session Insights again. If your folders are already like that, changing them does not help: Session Insights then could not find your Windows user folder or could not finish the check.

---

### `Paused`

Shown when the state is given, a flag is raised and the latest confirmation does not cover it.

---

Storing usage history is paused, because Session Insights cannot tell that every session folder it reads is yours. No new figures or names are stored. The pause deletes nothing: what is stored stays, also sessions that Session Insights started itself and otherwise removes. You can still use Clear or switch usage history off.

---

### `Resume`

Shown with `Paused`, when the raised folders can be confirmed.

---

To store again, read the text about usage history again and confirm your session folders. Sessions from the pause are then added as far as Claude Code and Copilot CLI still keep them, apart from usage from before a Clear.

---

### `NotWhilePaused`

Shown beside "Start a new project key", while paused.

---

This does not work while storing usage history is paused.

---

### `StoredWithoutRecord`

Shown when usage history is stored, a withdrawal of it did not finish and no permission for it is on record.

---

Usage history is stored, but there is no record of your permission. No new usage history is stored. You can delete it with Clear.

---

### `RecordLost`

Shown when usage history is stored and no permission or withdrawal for it is on record.

---

Session Insights still has stored usage history, but it has no record of your permission for it. The file with your answers is missing, cannot be read or holds no permission for it. No new usage history is stored and what is stored is kept until you choose.

---

### `NamesRecordLost`

Shown when names are stored, no permission or withdrawal for them is on record and the `RecordLost` message does not show.

---

Names of subagents, skills and plugins are still stored. The file with your answers is missing, cannot be read or holds no permission for them. No new names are stored and the stored ones are kept until you choose.

---

### `HistoryEarlierPermission`

Shown while a new text about usage history is not answered or was declined.

---

Your earlier permission still applies to the usage history that is already stored: it stays, and the Trends page still shows it. No new usage history is stored until you accept the changed text. To take that permission back and delete what is stored, choose "Withdraw and delete" in Settings, under Usage history.

---

### `NamesEarlierPermission`

Shown while a new text about names is not answered or was declined.

---

Your earlier permission still applies to the names that are already stored: they stay, and the Trends page still shows them. No new names are stored until you accept the changed text. To take that permission back and delete the names, choose "Delete names" in Settings, under Usage history.

---

### `RecordCannotOpen`

Shown while the file with the answers cannot be opened.

---

consents.json, the file with your answers, cannot be opened. Your earlier answers are kept and count again once the file can be read. Close the program that uses it, or check that your account is allowed to read it. Nothing new is stored until then. Clear deletes the stored usage history and names. Clear does not withdraw your permission.

---

### `RecordNewer`

Shown while the file with the answers is from a newer version.

---

Your answers were saved by a newer version of Session Insights. They are kept and count again once you update Session Insights. Nothing new is stored until then. Clear deletes the stored usage history and names. Clear does not withdraw your permission.

---

### `RestartNeeded`

Shown when usage history is given and the start-up work of the consent layer is not done.

---

Recording starts again after you restart Session Insights.

---

### `AnswerNotSavedCannotOpen`

Shown when an answer is refused because the file with the answers cannot be opened.

---

Your answer was not saved, because consents.json cannot be opened. Close the program that uses it, or check that your account is allowed to read it, and try again.

---

### `AnswerNotSavedNewer`

Shown when an answer is refused because the file with the answers is from a newer version.

---

Your answers were saved by a newer version of Session Insights. Update Session Insights to use them. Nothing was changed or deleted, and nothing new is stored.

---

### `WithdrawalNotSaved`

Shown when a withdrawal of usage history could not be saved.

---

Your withdrawal is not saved, because a file could not be read or written. Session Insights stores no new usage history until it restarts, and nothing was deleted. Withdraw again to save it.

---

### `NamesWithdrawalNotSaved`

Shown when a withdrawal of names could not be saved.

---

Your withdrawal for names is not saved, because a file could not be read or written. Session Insights stores no new names until it restarts, and nothing was deleted. Switch names off again to save it.

---

### `WithdrawalNotSavedCannotOpen`

Shown as `WithdrawalNotSaved`, while the file with the answers cannot be opened.

---

Your withdrawal is not saved, because a file could not be read or written. Session Insights stores no new usage history until it restarts, and nothing was deleted. Withdraw again to save it. To delete what is stored now, choose Clear. That deletes the usage history and the names.

---

### `NamesWithdrawalNotSavedCannotOpen`

Shown as `NamesWithdrawalNotSaved`, while the file with the answers cannot be opened.

---

Your withdrawal for names is not saved, because a file could not be read or written. Session Insights stores no new names until it restarts, and nothing was deleted. Switch names off again to save it. To delete what is stored now, choose Clear. That deletes the usage history and the names.

---

### `WithdrawalNotSavedNewer`

Shown as `WithdrawalNotSaved`, while the file with the answers is from a newer version.

---

Your withdrawal is not saved, because your answers were saved by a newer version of Session Insights. This version stores nothing new. Update Session Insights, then withdraw again. To delete what is stored now, choose Clear. That deletes the usage history and the names. After the update your earlier permission counts again, and storing goes on until you withdraw again.

---

### `NamesWithdrawalNotSavedNewer`

Shown as `NamesWithdrawalNotSaved`, while the file with the answers is from a newer version.

---

Your withdrawal for names is not saved, because your answers were saved by a newer version of Session Insights. This version stores nothing new. Update Session Insights, then switch names off again. To delete what is stored now, choose Clear. That deletes the usage history and the names. After the update your earlier permission counts again, and storing goes on until you withdraw again.

---

### `DeletionUnfinished`

Shown when usage history is withdrawn and something of it is still held.

---

Not everything is deleted yet. Choose Clear to try again. Session Insights also tries again at its next start.

---

### `DeletionUnknown`

Shown when usage history is withdrawn and the files cannot be listed.

---

Session Insights cannot check whether everything is deleted. Choose Clear to try again.

---
