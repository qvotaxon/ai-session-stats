import { formatCompact } from "@/lib/format";

const number = new Intl.NumberFormat("en", { maximumFractionDigits: 1 });

/** 18400 -> "18.4K" (compact above 1,000, docs/design-system/writing.md), 2.5 -> "2.5". */
export const formatNumber = (value: number): string =>
  Math.abs(value) >= 1000 ? formatCompact(value) : number.format(value);

/** A figure with its unit: "18.4K tokens". */
export const formatWithUnit = (value: number, unit: string): string => `${formatNumber(value)} ${unit}`;

/** A signed difference with its unit: "+97.5 tokens", "−3 tokens" (a real minus sign), "0 tokens". */
export const formatSigned = (difference: number, unit: string): string => {
  const sign = difference > 0 ? "+" : difference < 0 ? "\u2212" : "";
  return `${sign}${formatNumber(Math.abs(difference))} ${unit}`;
};

/** A sample with what it counts: "23 prompts". */
export const formatSample = (sample: number, sampleUnit: string): string => `${formatNumber(sample)} ${sampleUnit}`;
