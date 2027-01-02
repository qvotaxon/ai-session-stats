/** What the screens that start an AI run say about it (#958), shared so that they cannot drift apart. */
export const DETAILS_TITLE = "What is sent, and what stays";

export const CONFIGURATION_TEXT =
  "You or your organization can set the CLI to another provider. Session Insights does not check that configuration.";

export const CLAUDE_LOADS_TEXT = "Claude Code also loads your own CLAUDE.md and settings.";

const CLAUDE_NO_TRANSCRIPT = "Session Insights asks Claude Code not to save a transcript of the run";

const CLAUDE_KEEPS_FILES = "Claude Code can still keep some files of its own.";

export const CLAUDE_REPORT_STAYS_TEXT = `${CLAUDE_NO_TRANSCRIPT}. ${CLAUDE_KEEPS_FILES}`;

export const CLAUDE_EVOLVE_STAYS_TEXT = `${CLAUDE_NO_TRANSCRIPT}, and does not save the results itself. ${CLAUDE_KEEPS_FILES}`;
