import type { MetricInfo } from "@/components/ui/metric-info";

// The text of the info dialog and the card line of each trend card. docs/metrics.md holds the same text;
// trendInfo.test.ts keeps them equal.

/** The cards with a weekly chart. The names card has none. */
export type ChartCardId = "tokens" | "models" | "sessions" | "tools" | "hooks" | "skills" | "harness";
export type TrendCardId = ChartCardId | "names";

export type TrendCardInfo = MetricInfo & { cardLine: string };

export const TREND_CARD_INFO: Record<TrendCardId, TrendCardInfo> = {
  tokens: {
    title: "Tokens by type",
    lead: "How many tokens of each type the stored sessions of each week used.",
    source: "usage-history",
    useItTo: [
      "See which types of token make up the use of each week.",
      "Check how much of the input was written to or read from the cache.",
    ],
    terms: [
      {
        term: "Input tokens",
        meaning: "tokens sent to the model that were neither read from nor written to the cache.",
      },
      { term: "Output tokens", meaning: "tokens the model wrote, reasoning included." },
      { term: "Cache read and cache write", meaning: "tokens served from the prompt cache, and tokens stored in it." },
      { term: "Reasoning", meaning: "a part of the output tokens, not an extra type." },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      "Totals reported at the end of a session are not added to the weekly figures.",
      'A source that does not report a type shows "not available" for it, never 0.',
    ],
    readingTheFigures: [
      "The four types add up to the total; reasoning does not.",
      "Claude and Copilot count input differently, so their figures are not comparable.",
    ],
    howItIsCalculated: ["Each type is the sum of that field over the stored rows of the week, per source."],
    formula: "total = input + output + cache read + cache write",
    cardLine: "The mix of types follows how the CLI caches and how the work is shaped; no mix is a goal.",
  },
  models: {
    title: "Models",
    lead: "Which models the stored sessions of each week used, in tokens and in sessions.",
    source: "usage-history",
    useItTo: ["See which models the sessions of each source used.", "Notice when a model starts or stops appearing."],
    terms: [
      {
        term: "Model not recorded",
        meaning: "tokens of stored rows that hold tokens but no model name (Copilot only).",
      },
      {
        term: "Other models",
        meaning:
          "the sum of every model outside the four with the most tokens in the range, in the tokens chart and the table.",
      },
      {
        term: "Share of sessions",
        meaning: "sessions that used a model at least once, out of all sessions of that week.",
      },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      "A model that the CLI renames or versions shows as a new model.",
    ],
    readingTheFigures: [
      "Shares of sessions can add up to more than 100%, because one session can use several models.",
      "A share of sessions says a model was used, not for how much of the session.",
    ],
    howItIsCalculated: [
      "Tokens of a model are the sum of the four token types of its rows. Sessions of a model are the sessions with at least one row for it.",
    ],
    formula: "token share = tokens of one model ÷ tokens of all models",
    cardLine: "A share is a description, not a goal. Choose a model for the task.",
  },
  sessions: {
    title: "Sessions",
    lead: "How many sessions have stored rows in each week.",
    source: "usage-history",
    useItTo: ["See how much of each week the other figures rest on."],
    terms: [{ term: "Session", meaning: "one session of Claude Code or Copilot CLI that the usage history holds." }],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "Only sessions that the usage history holds are counted.",
      "A count says nothing about when or how long someone works.",
    ],
    readingTheFigures: [
      "A session with rows in two weeks counts in both, so the weeks do not add up to the number of sessions in the range.",
    ],
    howItIsCalculated: ["The number of different sessions over all stored rows of the week, per source."],
    formula: "sessions = different session ids in the week",
    cardLine: "More sessions is not better and fewer is not worse. How work is split over sessions follows the task.",
  },
  tools: {
    title: "Tool calls and failures",
    lead: "How many tool calls each week had, and how many of them failed.",
    source: "usage-history",
    useItTo: [
      "Check whether the share of failed tool calls changes after a change to the setup.",
      "See how many calls a failure rate rests on.",
    ],
    terms: [
      {
        term: "Failed",
        meaning: "the CLI marks the call unsuccessful. This includes calls that a permission refused.",
      },
      { term: "Too little data", meaning: "fewer than 100 tool calls in the week, so only the counts are shown." },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      'A week without any tool call has no rate: it is "not available", not 0%.',
    ],
    readingTheFigures: [
      "A rate says how often calls failed, not why.",
      "Claude and Copilot mark failure differently, so their rates are not comparable.",
    ],
    howItIsCalculated: [
      "Failed tool calls and all tool calls are summed over the stored rows of the week, per source.",
    ],
    formula: "failure rate = failed tool calls ÷ tool calls",
    cardLine:
      "A lower rate is not better in itself. Avoiding tools that can fail lowers the rate and makes the work worse.",
  },
  hooks: {
    title: "Hook runs and failures",
    lead: "How many hook runs were recorded each week, and how many failed.",
    source: "usage-history",
    useItTo: [
      "Check whether hooks fail more or less after a change to the setup.",
      "Notice a week in which hooks started to fail.",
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
      { term: "Too little data", meaning: "fewer than 100 hook runs in the week, so only the counts are shown." },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      "0 means that none was recorded. For hook runs, that is also the case when no hooks are set up.",
      'A week without a recorded hook run has no rate: it is "not available", not 0%.',
      "This card does not show how often a hook blocked an action or stopped the turn. A tool call that a hook blocked can count as a failed tool call.",
      "A Copilot block counts as an ordinary run, or as failed when Copilot records it as unsuccessful.",
      "Claude Code may not record every hook run. The rate is a share of the recorded runs, so it can be higher than the real one.",
      "For Claude, the summary that follows Stop hooks is not counted as a run.",
    ],
    readingTheFigures: [
      "A rate says how often hooks failed, not why.",
      "Claude and Copilot record failure differently, so their rates are not comparable.",
    ],
    howItIsCalculated: ["Recorded hook runs and failures are summed over the stored rows of the week, per source."],
    formula: "failure rate = failed hook runs ÷ hook runs",
    cardLine:
      "A lower rate is not better in itself, and is no reason to remove a hook. This card does not show how often a hook blocked an action or stopped the turn.",
  },
  skills: {
    title: "Skills and subagents",
    lead: "How often skills and subagents were called in each week, and in how many sessions.",
    source: "usage-history",
    useItTo: [
      "See whether the skills and subagents of the setup are in use.",
      "Notice a change after adding or removing one.",
    ],
    terms: [
      { term: "Invocation", meaning: "one call of a skill or a subagent." },
      {
        term: "Sessions with at least one",
        meaning: "sessions of the week that called one or more, out of all sessions of that week.",
      },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      "Agent invocations are not stored, so there is no figure for them.",
      "No name is shown here: these are counts.",
    ],
    readingTheFigures: [
      "A count moves when a CLI renames the tool or event it is read from, and then reads 0 without a signal.",
    ],
    howItIsCalculated: [
      "Invocations are summed over the stored rows of the week; sessions are those with a count above 0.",
    ],
    formula: "share of sessions = sessions with a call ÷ sessions of the week",
    cardLine: "More usage is not better. Calling skills or subagents to raise the count wastes tokens.",
  },
  names: {
    title: "Usage by name",
    lead: "Which skills, subagents and plugins the stored sessions used, by name, in the selected range.",
    source: "usage-history",
    useItTo: [
      "See which skills, subagents and plugins of the setup are in use.",
      "Notice that a name no longer appears after a change to the setup.",
    ],
    terms: [
      { term: "Invocation", meaning: "one call of a skill or a subagent, a skill from a plugin included." },
      {
        term: "Sessions",
        meaning: "the sessions that called the name at least once, out of all sessions of that source in the range.",
      },
      { term: "Name not recorded", meaning: "calls for which the CLI records no name." },
      {
        term: "Names kept for",
        meaning:
          "how many calls are in the list, Name not recorded included, when names were not kept for part of the history.",
      },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "Names are kept and shown only with your permission to keep them.",
      "A plugin's invocations are also counted under skills, so the kinds are never added up.",
      "Claude records no plugin name, so plugins are not available for Claude.",
      "There is no list of agents: no reader records an agent invocation.",
    ],
    readingTheFigures: [
      "A renamed skill, subagent or plugin shows as a new name.",
      "Claude and Copilot record different events, so their lists are not comparable.",
    ],
    howItIsCalculated: [
      "The invocations of a name are summed over the stored rows in the range, per source and kind.",
      "Names are listed most used first, then from A to Z.",
    ],
    formula: "sessions of a name = different sessions with a row for that name",
    cardLine: "The list describes the setup. A name high or low in it is not better or worse, and no target applies.",
  },
  harness: {
    title: "Harness in effect",
    lead: "In how many sessions of each week the MSDC harness was in effect.",
    source: "usage-history",
    useItTo: [
      "Check in how many sessions of each week there is evidence of the harness.",
      "Notice weeks in which fewer sessions show evidence of it, for example after an install on another profile.",
    ],
    terms: [
      {
        term: "In effect",
        meaning: "the session holds evidence that the harness was loaded or one of its skills was used.",
      },
      { term: "Share", meaning: "those sessions out of all sessions of the week." },
    ],
    aboutTheData: [
      "Claude and Copilot are shown side by side and never added up.",
      "A week without stored sessions is a gap in the chart, never 0.",
      "No harness version is named here.",
      "A session whose version is unknown still counts as in effect.",
    ],
    readingTheFigures: ["This is evidence that the harness was in effect, not that it helped or how well it worked."],
    howItIsCalculated: [
      "Sessions with a stored row that holds evidence of the harness are counted, per week and source.",
    ],
    formula: "share = sessions with the harness in effect ÷ sessions of the week",
    cardLine: "It is not an adoption target and says nothing about the user.",
  },
};
