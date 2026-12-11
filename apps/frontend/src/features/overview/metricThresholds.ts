/**
 * The thresholds of docs/metrics.md, in one place. They are observation-based and revisited when more data exists.
 * Colour is never the only signal: a caller always shows the number or text next to any level.
 */
export type ThresholdLevel = "none" | "warning" | "destructive";

/** The fewest tool calls or hook runs a failure rate needs before it can get a level. */
export const MIN_SAMPLE = 100;

const ALLOWANCE_WARNING_AT_REMAINING_PERCENT = 25;
const ALLOWANCE_DESTRUCTIVE_AT_REMAINING_PERCENT = 10;
export const TOOL_FAILURE_WARNING_FROM_PERCENT = 5;
export const HOOK_FAILURE_WARNING_FROM_PERCENT = 2;

export const hasEnoughSample = (total: number): boolean => total >= MIN_SAMPLE;

/**
 * A percentage rounded to the one decimal the pages show. Thresholds decide on this value, so the figure on screen and
 * the status always agree: a rate shown as "5.0%" is a warning.
 */
export const roundToTenth = (percent: number): number => Number(percent.toFixed(1));

/** The failure share in percent, rounded to one decimal, or null when there is nothing to divide by. */
export const failurePercent = (failures: number, total: number): number | null =>
  total > 0 ? roundToTenth((100 * failures) / total) : null;

/** Claude allowance, remaining share in percent (as shown, one decimal): warning at 25 or less, destructive at 10 or less. */
export const allowanceLevel = (remainingPercent: number): ThresholdLevel => {
  if (Number.isNaN(remainingPercent)) return "none";
  const shown = roundToTenth(remainingPercent);
  if (shown <= ALLOWANCE_DESTRUCTIVE_AT_REMAINING_PERCENT) return "destructive";
  if (shown <= ALLOWANCE_WARNING_AT_REMAINING_PERCENT) return "warning";
  return "none";
};

const failureRateLevel = (failures: number, total: number, warningFromPercent: number): ThresholdLevel => {
  const percent = failurePercent(failures, total);
  return percent !== null && hasEnoughSample(total) && percent >= warningFromPercent ? "warning" : "none";
};

/** Tool failures / tool calls: warning from 5%, only with at least 100 tool calls, never destructive. */
export const toolFailureLevel = (failures: number, calls: number): ThresholdLevel =>
  failureRateLevel(failures, calls, TOOL_FAILURE_WARNING_FROM_PERCENT);

/** Hook failures / hook runs: warning from 2%, only with at least 100 hook runs, never destructive. */
export const hookFailureLevel = (failures: number, runs: number): ThresholdLevel =>
  failureRateLevel(failures, runs, HOOK_FAILURE_WARNING_FROM_PERCENT);
