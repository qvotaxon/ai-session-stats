import type { MetricInfo } from "@/components/ui/metric-info";

// The text of the Home info dialogs. docs/metrics.md holds the same text; homeInfo.test.ts keeps them equal.

export const sessionsActiveInfo: MetricInfo = {
  title: "Sessions active",
  lead: "How many sessions had their last activity in the last 7 days, next to the number whose last activity fell in the 7 days before.",
  source: "transcripts",
  useItTo: [
    "See how many recent sessions there are to look back at.",
    "Check that Session Insights picks up your latest sessions.",
  ],
  terms: [
    { term: "Session", meaning: "one session of Claude Code or Copilot CLI, with its own transcript." },
    { term: "Last activity", meaning: "the latest activity that the session's transcript records." },
    { term: "Lower bound", meaning: "the real number is the same or higher." },
  ],
  aboutTheData: [
    "Claude Code and Copilot CLI sessions are counted together.",
    "A session counts once, by its last activity only.",
    "Sessions that Session Insights started itself, for a report or a skill analysis, are not counted.",
  ],
  readingTheFigures: [
    "A session that was active in both periods counts only in the last 7 days, so the figure for the 7 days before is a lower bound.",
    "A count says nothing about when or how long someone works. More is not better and fewer is not worse.",
  ],
  howItIsCalculated: [
    "The last 7 days end at the time of the snapshot, which is shown at the bottom of Home.",
    "The 7 days before end where the last 7 days begin, so the two periods do not overlap.",
  ],
  formula: "sessions active = sessions with their last activity in the last 7 days",
};

export const sessionsIndexedInfo: MetricInfo = {
  title: "Sessions indexed",
  lead: "How many sessions Session Insights has found and read.",
  source: "transcripts",
  useItTo: [
    "See how many sessions the totals on Home rest on.",
    "Check that Session Insights finds your Claude Code and Copilot CLI sessions.",
  ],
  terms: [
    { term: "Session", meaning: "one session of Claude Code or Copilot CLI, with its own transcript." },
    { term: "Indexed", meaning: "Session Insights has read the session's transcript and uses it for its figures." },
    { term: "All indexed history", meaning: "every session whose transcript still exists." },
  ],
  aboutTheData: [
    "Claude Code and Copilot CLI sessions are counted together.",
    "A resumed or forked session that gets a new id counts as a session of its own.",
    "A session whose transcript was deleted is not counted.",
    "Sessions that Session Insights started itself, for a report or a skill analysis, are not counted.",
  ],
  readingTheFigures: [
    "The figure can go down. Claude Code deletes older transcripts by itself, by default after 30 days. It can keep sessions from Claude Desktop longer.",
    "A count is neither good nor bad.",
  ],
  howItIsCalculated: [
    "Session Insights reads the transcripts each time it starts, and new or changed ones while it runs.",
  ],
  formula: "sessions indexed = Claude Code sessions + Copilot CLI sessions",
};

export const tokensRecordedInfo: MetricInfo = {
  title: "Tokens recorded",
  lead: "How many tokens all indexed sessions used together.",
  source: "transcripts",
  useItTo: [
    "See how much token use the indexed sessions add up to.",
    "Put the tokens of one session next to the total.",
  ],
  callout: "This is not a balance. It does not show how much of a limit is left.",
  terms: [
    { term: "Token", meaning: "a small piece of text that a model reads or writes." },
    { term: "Input tokens", meaning: "tokens sent to the model that were neither read from nor written to the cache." },
    { term: "Output tokens", meaning: "tokens the model wrote, reasoning included." },
    { term: "Cache read and cache write", meaning: "tokens served from the prompt cache, and tokens stored in it." },
  ],
  aboutTheData: [
    "Claude Code and Copilot CLI sessions are added up.",
    "Tokens of subagents are included.",
    "Tokens that a Session Insights report used are not included.",
    "Only sessions whose transcript still exists are included.",
    "A resumed or forked session can hold copies of earlier activity. Those copies count again.",
  ],
  readingTheFigures: [
    "The total adds up different types of tokens, so it says nothing about cost.",
    "Claude Code and Copilot CLI count input differently, so the total is a mix of two ways of counting.",
    "A total is neither good nor bad.",
  ],
  howItIsCalculated: [
    "For Claude Code, a message that one session holds more than once counts once in that session.",
    "For Copilot CLI, the totals that it records when a session closes are used, plus the use recorded after that.",
  ],
  formula: "tokens recorded = input + output + cache read + cache write",
};

export const toolFailuresInfo: MetricInfo = {
  title: "Tool failures",
  lead: "How many tool calls failed, and what share of all tool calls that is.",
  source: "transcripts",
  useItTo: [
    "Notice when tool calls fail often enough to be worth a closer look.",
    "Decide whether to look for a cause in the setup, a repository or a tool.",
  ],
  callout: "Some failures are normal. A refused call and a command that ends with an error both count.",
  terms: [
    { term: "Tool call", meaning: "one use of a tool by an agent, such as running a command or editing a file." },
    { term: "Failed", meaning: "the CLI marks the call unsuccessful. This includes calls that a permission refused." },
    { term: "Failure rate", meaning: "failed tool calls out of all tool calls." },
    { term: "Too little data", meaning: "fewer than 100 tool calls, so the tile shows no rate and no warning." },
  ],
  aboutTheData: [
    "Claude Code and Copilot CLI calls are added up.",
    "Tool calls of subagents are included.",
    "Tool calls of a Session Insights report are not included.",
    "Only sessions whose transcript still exists are included.",
    "A resumed or forked session can hold copies of earlier activity. Those copies count again.",
  ],
  readingTheFigures: [
    "From 5% the tile shows a warning. It is a prompt to look, not a verdict.",
    "The rate says how often calls failed, not why.",
    "It covers all indexed history, so a recent change shows only slowly.",
    "Claude Code and Copilot CLI mark failure differently, so the rate is a mix of two ways of counting.",
  ],
  howItIsCalculated: ["The rate is shown with at most one decimal, and the warning looks at the rate as shown."],
  formula: "failure rate = failed tool calls ÷ all tool calls",
};

export const claudeAllowanceInfo: MetricInfo = {
  title: "Claude allowance",
  lead: "How much of your Claude subscription limits is left, as Claude Code reports it.",
  source: "claude-status-line",
  useItTo: ["See how much is left before you start a large task.", "Decide whether to start now or after the reset."],
  terms: [
    {
      term: "5-hour limit and 7-day limit",
      meaning: "the two usage limits that Claude Code reports, each for its own period.",
    },
    { term: "Remaining", meaning: "the share of a limit that is not used yet." },
    { term: "Resets", meaning: "the time at which Claude Code says the limit starts again." },
    { term: "Stale", meaning: "the last report is more than 15 minutes old." },
  ],
  aboutTheData: [
    "The figures come from Claude Code's status line, not from your transcripts. They are there only when the status line runs the Session Insights script.",
    "Claude Code gives the status line more than these limits. The script uses only the limits.",
    "Session Insights keeps only the latest percentages, reset times and update time, in its data folder. If that folder is synchronised or on a network, that is where they are kept.",
    "Each report replaces the one before. A report without limits does that too, so the card can be empty until Claude Code reports them again.",
    "A limit that Claude Code does not report is not shown.",
    "Copilot limits are not shown.",
  ],
  readingTheFigures: [
    "The meter shows what is left, not what is used.",
    'At 25% or less it says "Low", at 10% or less "Very low".',
    "The figures change only when Claude Code updates its status line, so an old report can differ from the real limit.",
  ],
  howItIsCalculated: [
    "Claude Code reports the share that is used. Session Insights subtracts it from 100% and rounds to one decimal.",
    "Session Insights does not estimate the limits from your tokens.",
  ],
  formula: "remaining = 100% - used",
};

export const recentSessionsInfo: MetricInfo = {
  title: "Recently active sessions",
  lead: "The tokens, tool calls and last activity of the three sessions that were active last.",
  source: "transcripts",
  useItTo: [
    "Find the session to continue with.",
    "See how many tokens and tool calls a recent session has used so far.",
  ],
  terms: [
    { term: "Lifetime tokens", meaning: "all tokens of the whole session, not of a period." },
    { term: "Tool calls", meaning: "how many times an agent used a tool in the session." },
    { term: "Last activity", meaning: "the latest activity that the session's transcript records." },
  ],
  aboutTheData: [
    "Tokens and tool calls of subagents are included.",
    "Tokens and tool calls of a Session Insights report are not included.",
    "A resumed or forked session can hold copies of earlier activity. Those copies count again.",
    "Sessions that Session Insights started itself, for a report or a skill analysis, are not listed.",
  ],
  readingTheFigures: [
    "Lifetime tokens add up every request, so they are not the size of the current context.",
    "Claude Code and Copilot CLI count input differently, so compare tokens within one CLI.",
    "None of the three figures is good or bad.",
  ],
  howItIsCalculated: ["Sessions are sorted by their last activity, and the first three are shown."],
  formula: "lifetime tokens = input + output + cache read + cache write",
};
