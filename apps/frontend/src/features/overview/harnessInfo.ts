import type { MetricInfo } from "@/components/ui/metric-info";

// The text of the Harness info dialogs. docs/metrics.md holds the same text; harnessInfo.test.ts keeps them equal.

export const versionEvidenceInfo: MetricInfo = {
  title: "Version evidence and session health",
  lead: "How often tool calls and hooks failed under each harness version you ran.",
  source: "transcripts",
  useItTo: [
    "Check whether tool or hook failures went up or down after a harness update.",
    "Decide whether a harness version is worth a closer look.",
    "Judge how much of your activity a comparison rests on before you trust it.",
  ],
  callout: "Failure rates show how smoothly sessions ran, not whether a harness version makes you more effective.",
  terms: [
    {
      term: "Harness version",
      meaning: "the version of the MSDC harness plugin that was loaded when the activity happened.",
    },
    {
      term: "Start",
      meaning:
        "a moment the harness was loaded and reported its version. For Claude, that is a new, resumed or compacted session; for Copilot, a session start.",
    },
    {
      term: "Tied to a version",
      meaning: "a tool call or hook that began after a start counts for that start's version, until the next start.",
    },
    {
      term: "Failure rate",
      meaning:
        "failed tool calls, or failed hook runs, out of all of them tied to that version. A Claude hook recorded as blocking an action or stopping the turn is not counted as failed.",
    },
    { term: "Session evidence", meaning: "sessions that name a harness version, out of all your sessions." },
    { term: "Health-event attribution", meaning: "tool calls and hook runs tied to a version, out of all of them." },
    {
      term: "Not attributed",
      meaning: "no tool call, or in the Hook failures column no hook run, is tied to the version of this row.",
    },
  ],
  aboutTheData: [
    "Tool calls and hooks of subagents are never tied to a version.",
    "Copilot skill calls name a version but start nothing, so no activity is tied to them.",
    "Activity before the first start of a session, or at the same moment as a start, is not tied to a version.",
    "A start that printed nothing from the harness is not counted and changes nothing.",
    "When the version line and the install folder disagree, or the folder names more than one version, that start's version is unknown, and so is everything until the next start.",
    "If any start in a session has no time recorded, nothing in that session is tied to a version.",
  ],
  readingTheFigures: [
    "A session that spans a harness update appears in more than one row, so rows can overlap.",
    "From 5% of tool calls or 2% of hook runs, a row gets a warning. It is a prompt to look, not a verdict.",
    "Below 100 tool calls or hook runs, a row gets no warning, and a difference between rows says little.",
    "Rows can differ because of the projects, models and tasks you worked on, not only the version.",
    "Figures are rebuilt each time the app starts, so they can change after an app update.",
  ],
  howItIsCalculated: [
    "Claude: when a session starts, resumes or is compacted, the harness's start-up output names its version. Harness 0.34.1 and later print a version line. For older versions, the version is read from the folder the harness is installed in.",
    "Copilot: a start counts when Copilot's session-start hook prints the harness's version line.",
    "A tool call or hook is tied to the last start before it, if it began after that start.",
  ],
  formula: "failure rate = failures ÷ tool calls (or hook runs) tied to this version",
};

export const usageInfo: MetricInfo = {
  title: "Usage",
  lead: "How often you started each harness version, and how sure that version is.",
  source: "transcripts",
  useItTo: [
    "See which harness versions you actually ran, and how often.",
    "Judge how many starts a row's failure rates rest on.",
    "Find old installs that still run a harness version before 0.34.1.",
  ],
  terms: [
    {
      term: "Start",
      meaning:
        "a moment the harness was loaded and reported its version. For Claude, that is a new, resumed or compacted session; for Copilot, a session start. One session can have several starts.",
    },
    {
      term: "Inferred",
      meaning:
        "the version was read from the folder the harness is installed in, because the harness did not print its version line.",
    },
    { term: "Skill call", meaning: "a Copilot skill from the harness that named this version. It is not a start." },
  ],
  aboutTheData: [
    "One start counts once, however many start-up messages it wrote.",
    "A start whose version is unknown is on no row.",
    "Each skill call that names the harness and this version counts once. A skill call without a version is on no row.",
  ],
  readingTheFigures: [
    "Usage can be higher than Sessions, because one session can have several starts.",
    "An inferred version is very likely right, but the harness did not confirm it.",
  ],
  howItIsCalculated: [
    "Starts with a version line and inferred starts are counted separately and added up.",
    "Skill calls are counted from Copilot's skill events that name the harness and a version.",
  ],
  formula: "starts = starts with a version line + inferred starts",
};

export const sessionEvidenceInfo: MetricInfo = {
  title: "Session evidence",
  lead: "How many of all indexed sessions name a harness version.",
  source: "transcripts",
  useItTo: [
    "Judge how much of your history the version table covers.",
    "Understand why a session is not in the table.",
  ],
  terms: [
    { term: "Harness version", meaning: "the version of the MSDC harness plugin that was loaded in the session." },
    {
      term: "Names a version",
      meaning:
        "the transcript shows the version, in the harness's start-up output, in the folder it is installed in, or in a Copilot skill call.",
    },
  ],
  aboutTheData: [
    "Claude Code and Copilot CLI sessions are counted together.",
    "A session counts once, however many versions it names.",
    "A resumed or forked session that gets a new id counts as a session of its own.",
    "A start whose version is unknown does not count.",
    "Sessions that ran without the harness are part of the total.",
  ],
  readingTheFigures: [
    "This is a coverage figure, not a quality figure.",
    "A session that names no version can still have used the harness.",
  ],
  howItIsCalculated: [
    "The first number is the sessions that name a version at least once. The second is all indexed sessions.",
  ],
  formula: "session evidence = sessions that name a harness version ÷ all indexed sessions",
};

export const healthEventAttributionInfo: MetricInfo = {
  title: "Health-event attribution",
  lead: "How many tool calls and hook runs could be tied to a harness version.",
  source: "transcripts",
  useItTo: [
    "Judge how much activity the failure rates in the table rest on.",
    "See how much activity is in no row of the table.",
  ],
  terms: [
    { term: "Health event", meaning: "a tool call or a hook run." },
    {
      term: "Tied to a version",
      meaning: "a tool call or hook that began after a start counts for that start's version, until the next start.",
    },
    { term: "Start", meaning: "a moment the harness was loaded and reported its version." },
    { term: "Unattributed", meaning: "tied to no version." },
  ],
  aboutTheData: [
    "Tool calls and hooks of subagents are in the total, but are never tied to a version.",
    "Activity of sessions without the harness is in the total too.",
    "Activity before the first start of a session, or at the same moment as a start, is not tied to a version.",
    "Activity after a start whose version is unknown is not tied to a version, until the next start.",
    "Copilot skill calls name a version but start nothing, so no activity is tied to them.",
    "If any start in a session has no time recorded, nothing in that session is tied to a version.",
    "A tool call without a recorded start time, or a Claude hook without a recorded duration, is not tied to a version.",
    "A resumed or forked session can hold copies of earlier activity. Those copies count again.",
  ],
  readingTheFigures: [
    "This is a coverage figure, not a quality figure.",
    "It can stay well below the total when subagents do much of the work.",
  ],
  howItIsCalculated: [
    "The first number is the tool calls and hook runs tied to a version. The second is all of them, in all indexed sessions.",
  ],
  formula: "unattributed = all tool calls and hook runs - those tied to a version",
};

export const hookFailuresInfo: MetricInfo = {
  title: "Hook failures",
  lead: "How many recorded hook runs failed, and what share of all recorded hook runs that is.",
  source: "transcripts",
  useItTo: [
    "Notice when hooks fail often enough to be worth a closer look.",
    "Include the hook runs that are in no row of the table.",
  ],
  terms: [
    {
      term: "Hook run",
      meaning:
        "one run of a command that the CLI starts by itself at a set moment, because the setup or a plugin asks for it.",
    },
    {
      term: "Failed",
      meaning:
        "the CLI recorded the run as unsuccessful. For Claude this includes a hook that was cancelled, but not one recorded as blocking an action or stopping the turn.",
    },
    { term: "Failure rate", meaning: "failed hook runs out of all recorded hook runs." },
  ],
  aboutTheData: [
    "All hooks count, not only those of the MSDC harness, whether or not a harness version is known.",
    "Claude Code and Copilot CLI hook runs are added up.",
    "Hook runs of subagents are included.",
    "Hook runs of a Session Insights report are not included.",
    "A resumed or forked session can hold copies of earlier activity. Those copies count again.",
  ],
  readingTheFigures: [
    "From 2% the line shows a warning, and only with at least 100 hook runs. It is a prompt to look, not a verdict.",
    "Claude Code may not record every hook run, so the rate can be higher than the real one.",
    "The rate says how often hooks failed, not why.",
    "Claude Code and Copilot CLI record failure differently, so the rate is a mix of two ways of counting.",
  ],
  howItIsCalculated: ["The rate is shown with at most one decimal, and the warning looks at the rate as shown."],
  formula: "failure rate = failed hook runs ÷ all recorded hook runs",
};

export const sessionsPerVersionInfo: MetricInfo = {
  title: "Sessions per version",
  lead: "How many different sessions named the harness version of this row.",
  source: "transcripts",
  useItTo: [
    "Judge how many sessions a row rests on.",
    "See which harness versions and CLI versions your sessions ran with.",
  ],
  terms: [
    { term: "Row", meaning: "one combination of CLI, harness version and CLI version." },
    {
      term: "Names a version",
      meaning:
        "the transcript shows the version, in the harness's start-up output, in the folder it is installed in, or in a Copilot skill call.",
    },
  ],
  aboutTheData: [
    "A session counts once in a row, however many starts it has there.",
    "A resumed or forked session that gets a new id counts as a session of its own.",
    "A Copilot session in which only a skill call names the version counts too.",
    "A session that names no version is in no row.",
  ],
  readingTheFigures: [
    "A session that spans an update of the harness or the CLI counts in more than one row, so the rows can add up to more than all sessions.",
    "Usage can be higher than Sessions, because one session can have several starts.",
  ],
  howItIsCalculated: [
    "For each row, the different sessions that named that harness version under that CLI version are counted.",
  ],
  formula: "sessions = different sessions that named this harness version and CLI version",
};
