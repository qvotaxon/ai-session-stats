import metrics from "../../../../../docs/metrics.md?raw";
import type { MetricInfo } from "@/components/ui/metric-info";

/** Reads the info dialog sections of docs/metrics.md, for the tests that keep the content modules equal to it. */

const lines = (text: string) => text.replace(/\r\n/g, "\n").split("\n");

/** The lines of a `##` or `###` section, from its heading up to the next `##` or `###`. */
export const section = (heading: string): string[] => {
  const all = lines(metrics);
  const start = all.findIndex((line) => line === heading);
  if (start < 0) throw new Error(`docs/metrics.md has no section "${heading}"`);
  const length = all.slice(start + 1).findIndex((line) => /^#{2,3} /.test(line));
  return all.slice(start, length < 0 ? undefined : start + 1 + length);
};

/** The `- ` lines under a bold label such as `**Use it to**`, up to the next blank line. */
export const listUnder = (body: string[], label: string): string[] => {
  const start = body.findIndex((line) => line === label);
  if (start < 0) return [];
  const items: string[] = [];
  for (const line of body.slice(start + 1)) {
    if (!line.startsWith("- ")) break;
    items.push(line.slice(2));
  }
  return items;
};

export const labelled = (body: string[], label: string): string | undefined =>
  body.find((line) => line.startsWith(`${label} `))?.slice(label.length + 1);

export const strings = (info: MetricInfo): string[] => [
  info.title,
  info.lead,
  ...(info.callout ? [info.callout] : []),
  ...info.useItTo,
  ...info.terms.flatMap((t) => [t.term, t.meaning]),
  ...info.aboutTheData,
  ...info.readingTheFigures,
  ...info.howItIsCalculated,
  ...(info.formula ? [info.formula] : []),
];
