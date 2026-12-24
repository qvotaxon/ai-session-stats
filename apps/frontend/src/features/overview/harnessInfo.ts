import type { MetricInfo } from "@/components/ui/metric-info";

// The text of both Harness info dialogs. docs/metrics.md holds the same text; harnessInfo.test.ts keeps them equal.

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
