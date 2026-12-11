/**
 * The thresholds of docs/metrics.md, in one place. They are observation-based and revisited when more data exists.
 * Colour is never the only signal: a caller always shows the number or text next to any level.
 *
 * Every percentage is held as whole tenths of a percent (1000 = 100.0%) and rounded half up, in integer arithmetic.
 * The same tenths give the text on the page and the threshold decision, so the two always agree: a rate shown as
 * "5%" is a warning, and no floating-point midpoint can differ between the rules.
 */
export type ThresholdLevel = "none" | "warning" | "destructive";

/** The fewest tool calls or hook runs a failure rate needs before it can get a level. */
export const MIN_SAMPLE = 100;

const ALLOWANCE_WARNING_AT_TENTHS = 250;
const ALLOWANCE_DESTRUCTIVE_AT_TENTHS = 100;
export const TOOL_FAILURE_WARNING_FROM_PERCENT = 5;
export const HOOK_FAILURE_WARNING_FROM_PERCENT = 2;

export const hasEnoughSample = (total: number): boolean => total >= MIN_SAMPLE;

/** failures / total in tenths of a percent, rounded half up: round(1000 * failures / total), or null without a total. */
export const failureTenths = (failures: number, total: number): number | null =>
  total > 0 ? Math.floor((2000 * failures + total) / (2 * total)) : null;

/**
 * The one text format for a percentage: one decimal, and no trailing ".0" ("5%", "2.2%", "24.9%"). 54 -> "5.4%".
 * Integer arithmetic only, so there is no rounding at this step.
 */
export const formatTenths = (tenths: number): string => {
  const whole = Math.floor(tenths / 10);
  const decimal = tenths - whole * 10;
  return decimal === 0 ? `${whole}%` : `${whole}.${decimal}%`;
};

/** The failure rate as text with the shared format, or null without a total. */
export const failureRateText = (failures: number, total: number): string | null => {
  const tenths = failureTenths(failures, total);
  return tenths === null ? null : formatTenths(tenths);
};

/**
 * The share of an allowance window that remains, in tenths of a percent. The reported used percentage is read to
 * hundredths (this removes floating-point noise), subtracted from 100% in whole hundredths, clamped to 0 to 100%, and
 * rounded half up to tenths: 75.05% used leaves 24.95%, which is 25.0%.
 */
export const remainingTenths = (usedPercentage: number): number => {
  if (Number.isNaN(usedPercentage)) return 0;
  const remainingHundredths = Math.min(10_000, Math.max(0, 10_000 - Math.round(usedPercentage * 100)));
  return Math.floor((remainingHundredths + 5) / 10);
};

/** Claude allowance, remaining share in tenths of a percent: warning at 25.0% or less, destructive at 10.0% or less. */
export const allowanceLevel = (remainingInTenths: number): ThresholdLevel => {
  if (remainingInTenths <= ALLOWANCE_DESTRUCTIVE_AT_TENTHS) return "destructive";
  if (remainingInTenths <= ALLOWANCE_WARNING_AT_TENTHS) return "warning";
  return "none";
};

const failureRateLevel = (failures: number, total: number, warningFromPercent: number): ThresholdLevel => {
  const tenths = failureTenths(failures, total);
  return tenths !== null && hasEnoughSample(total) && tenths >= warningFromPercent * 10 ? "warning" : "none";
};

/** Tool failures / tool calls: warning from 5%, only with at least 100 tool calls, never destructive. */
export const toolFailureLevel = (failures: number, calls: number): ThresholdLevel =>
  failureRateLevel(failures, calls, TOOL_FAILURE_WARNING_FROM_PERCENT);

/** Hook failures / hook runs: warning from 2%, only with at least 100 hook runs, never destructive. */
export const hookFailureLevel = (failures: number, runs: number): ThresholdLevel =>
  failureRateLevel(failures, runs, HOOK_FAILURE_WARNING_FROM_PERCENT);
