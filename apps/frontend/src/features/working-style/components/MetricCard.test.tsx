import { act, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { cloneElement, type ReactElement } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TooltipProvider } from "@/components/ui/tooltip";
import type { MetricInfo } from "@/components/ui/metric-info";
import {
  buildSeriesState,
  formatTooLittleData,
  singleWeekState,
  type SeriesInput,
  type WeekPoint,
} from "../comparison";
import { METRICS, type MetricEntry } from "../metrics";
import { MetricCard, type CardView } from "./MetricCard";

// jsdom has no layout, so the responsive container would give the chart no size and draw nothing.
vi.mock("recharts", async (importOriginal) => {
  const actual = await importOriginal<typeof import("recharts")>();
  return {
    ...actual,
    ResponsiveContainer: ({ children }: { children: ReactElement<{ width?: number; height?: number }> }) =>
      cloneElement(children, { width: 400, height: 128 }),
  };
});

const info: MetricInfo = {
  title: "Fixture dialog",
  lead: "A lead.",
  source: "transcripts",
  useItTo: [],
  terms: [],
  aboutTheData: [],
  readingTheFigures: [],
  howItIsCalculated: [],
};

const metric = (id: string): MetricEntry => {
  const entry = METRICS.find((m) => m.id === id);
  if (!entry) throw new Error(id);
  return entry;
};

/** Wednesday 16 Dec 2026, in the week 2026-W51. */
const today = new Date(2026, 11, 16);

const week = (n: number, value: number, sample = 30): WeekPoint => ({
  weekId: `2026-W${String(n).padStart(2, "0")}`,
  complete: true,
  value,
  sample,
  meetsMinimum: true,
});
const thin = (n: number, sample = 12): WeekPoint => ({ ...week(n, 0, sample), value: null, meetsMinimum: false });
const current = (value: number | null, sample: number, meetsMinimum: boolean): WeekPoint => ({
  weekId: "2026-W51",
  complete: false,
  value,
  sample,
  meetsMinimum,
});

const seriesState = (entry: MetricEntry, weeks: WeekPoint[], overrides: Partial<SeriesInput> = {}) =>
  buildSeriesState({
    weeks,
    range: 13,
    unit: entry.unit,
    minimum: entry.minimum,
    sampleUnit: entry.sampleUnit,
    comparison: entry.comparison,
    showInProgress: entry.showInProgress,
    ...overrides,
  });

const fiveWeeks = [week(46, 10), week(47, 12), week(48, 14), week(49, 16), week(50, 30, 23)];

const renderCard = (entry: MetricEntry, view: CardView, props: { taskTypeFilterSet?: boolean } = {}) =>
  render(
    <TooltipProvider>
      <MetricCard metric={entry} view={view} info={info} today={today} {...props} />
    </TooltipProvider>,
  );

const seriesView = (entry: MetricEntry, weeks: WeekPoint[]): CardView => ({
  status: "series",
  state: seriesState(entry, weeks),
});

const contextSize = metric("context-size");

afterEach(() => vi.useRealTimers());

const slot = (container: HTMLElement, name: string) => container.querySelector<HTMLElement>(`[data-slot="${name}"]`);
const lineCount = (container: HTMLElement) => container.querySelectorAll(".recharts-line").length;
/** The table is closed until asked for, so it is opened before its rows are read. */
const openRows = async (container: HTMLElement) => {
  await userEvent.setup().click(screen.getByRole("button", { name: "Figures per week" }));
  return [...container.querySelectorAll('[data-slot="week-table"] tbody tr')].map((row) => row.textContent);
};

describe("MetricCard states of a series card", () => {
  it("shows the signed difference with its basis and sample", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks));
    expect(slot(container, "difference")).toHaveTextContent("+17 tokens vs your median of 4 earlier weeks (13 tokens)");
    expect(slot(container, "compared")).toHaveTextContent("30 tokens");
    expect(slot(container, "compared")).toHaveTextContent("Week of 7 Dec, 23 prompts");
    expect(slot(container, "no-comparison")).toBeNull();
  });

  it("keeps the value and says how many earlier weeks are missing", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks.slice(2)));
    expect(slot(container, "compared")).toHaveTextContent("30 tokens");
    expect(slot(container, "no-comparison")).toHaveTextContent(
      "No comparison: too little data, 2 of 4 earlier weeks with data.",
    );
    expect(slot(container, "difference")).toBeNull();
  });

  it("says what is missing when the last complete week is below its minimum", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks.slice(0, 4), thin(50, 12)]));
    expect(slot(container, "empty-line")).toHaveTextContent("Week of 7 Dec");
    expect(slot(container, "empty-line")).toHaveTextContent("too little data, 12 of 20 prompts");
    expect(slot(container, "compared")).toBeNull();
  });

  it("says there is no complete week yet and shows the week in progress", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [current(18400, 23, true)]));
    expect(slot(container, "empty-line")).toHaveTextContent("No complete week yet.");
    expect(slot(container, "series-chart")).toBeNull();
    expect(slot(container, "in-progress")).toHaveTextContent(
      "This week so far, 14 to 16 Dec: 18.4K tokens, 23 prompts. Not compared: the week is not complete.",
    );
  });

  it("shows a loading skeleton and an error with a retry", async () => {
    const { container, rerender } = renderCard(contextSize, { status: "loading" });
    expect(slot(container, "metric-card-skeleton")).not.toBeNull();
    const onRetry = vi.fn();
    rerender(
      <TooltipProvider>
        <MetricCard
          metric={contextSize}
          view={{ status: "error", error: new Error("The read failed."), onRetry }}
          info={info}
          today={today}
        />
      </TooltipProvider>,
    );
    await userEvent.setup().click(screen.getByRole("button", { name: "Try again" }));
    expect(onRetry).toHaveBeenCalledOnce();
  });

  it("opens the info dialog from the info button", async () => {
    renderCard(contextSize, { status: "loading" });
    await userEvent.setup().click(screen.getByRole("button", { name: "About Context size per prompt" }));
    expect(await screen.findByRole("dialog", { name: "Fixture dialog" })).toBeInTheDocument();
  });

  it("says a metric without a task-type dimension is not available for one task type", () => {
    const permission = metric("permission-waits");
    const { container, rerender } = renderCard(permission, seriesView(permission, fiveWeeks), {
      taskTypeFilterSet: true,
    });
    expect(slot(container, "empty-line")).toHaveTextContent("this figure follows the permission setup");
    const parallel = metric("parallel-tasks");
    rerender(
      <TooltipProvider>
        <MetricCard
          metric={parallel}
          view={seriesView(parallel, fiveWeeks)}
          info={info}
          today={today}
          taskTypeFilterSet
        />
      </TooltipProvider>,
    );
    expect(slot(container, "empty-line")).toHaveTextContent("this figure spans several sessions at once");
  });

  it("keeps the figure of a task-type metric when the filter is set", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks), { taskTypeFilterSet: true });
    expect(slot(container, "compared")).not.toBeNull();
  });
});

describe("colour and badges", () => {
  const views: [string, MetricEntry, CardView][] = [
    ...METRICS.filter((m) => m.kind === "series").flatMap((m): [string, MetricEntry, CardView][] => [
      [`${m.id} comparison`, m, seriesView(m, [...fiveWeeks, current(8, 1, false)])],
      [`${m.id} no comparison`, m, seriesView(m, fiveWeeks.slice(3))],
      [`${m.id} too little data`, m, seriesView(m, [thin(50)])],
      [`${m.id} in progress`, m, seriesView(m, [...fiveWeeks, current(8, 40, true)])],
      [`${m.id} loading`, m, { status: "loading" }],
    ]),
    [
      "categoryRows",
      metric("build-test-failures"),
      {
        status: "single",
        state: singleWeekState({
          kind: "categoryRows",
          week: { weekId: "2026-W50", categories: [{ category: "node:test", runs: 200, failures: 10 }] },
        }),
      },
    ],
    [
      "share",
      metric("effort-rating-share"),
      {
        status: "single",
        state: singleWeekState({
          kind: "share",
          week: {
            weekId: "2026-W50",
            ratedSessions: 5,
            sessions: 9,
            counts: { smooth: 3, someFriction: 1, hardGoing: 1 },
          },
        }),
      },
    ],
  ];

  it.each(views)("%s has no status class and no badge", (_name, entry, view) => {
    const { container } = renderCard(entry, view);
    // `aria-invalid:` variants of the shared button and input belong to form fields, not to a figure.
    const classes = [...container.querySelectorAll("[class]")]
      .flatMap((el) => (el.getAttribute("class") ?? "").split(/\s+/))
      .filter((token) => !token.includes("aria-invalid:"))
      .join(" ");
    expect(classes).not.toMatch(/(success|warning|destructive)/);
    expect(container.querySelector('[data-slot="badge"]')).toBeNull();
  });
});

describe("the chart", () => {
  const seriesCards = METRICS.filter((m) => m.kind === "series");

  it.each(seriesCards.map((m) => [m.id, m] as const))(
    "%s draws at most two series: the value and, only with a comparison, the median",
    (_id, entry) => {
      const comparing = renderCard(entry, seriesView(entry, fiveWeeks));
      expect(lineCount(comparing.container)).toBe(entry.comparison ? 2 : 1);
      comparing.unmount();
      const noComparison = renderCard(entry, seriesView(entry, fiveWeeks.slice(3)));
      expect(lineCount(noComparison.container)).toBe(1);
    },
  );

  it("draws no median for the permission waits card, whose rule has no comparison", () => {
    const permission = metric("permission-waits");
    const { container } = renderCard(permission, seriesView(permission, fiveWeeks));
    expect(lineCount(container)).toBe(1);
    expect(slot(container, "difference")).toBeNull();
  });

  it("draws no chart for the build and test card and the effort share", () => {
    for (const [id, view] of [
      [
        "build-test-failures",
        singleWeekState({
          kind: "categoryRows",
          week: { weekId: "2026-W50", categories: [{ category: "node:test", runs: 200, failures: 10 }] },
        }),
      ],
      ["effort-rating-share", singleWeekState({ kind: "share", week: { weekId: "2026-W50", ratedSessions: 4 } })],
    ] as const) {
      const { container, unmount } = renderCard(metric(id), { status: "single", state: view });
      expect(lineCount(container)).toBe(0);
      expect(slot(container, "series-chart")).toBeNull();
      unmount();
    }
  });

  it("gives a week below its minimum a table row that says what is missing, and every other row its sample", async () => {
    const { container } = renderCard(
      contextSize,
      seriesView(contextSize, [week(46, 10), thin(47, 7), week(48, 14), week(49, 16), week(50, 30, 23)]),
    );
    const all = await openRows(container);
    expect(all).toContain(`Week of 16 Nov${formatTooLittleData({ have: 7, need: 20, sampleUnit: "prompts" })}`);
    expect(all.filter((r) => r?.includes("prompts"))).toHaveLength(5);
  });

  it("adds the median and the week in progress to the table as labelled rows", async () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks, current(8, 40, true)]));
    const all = await openRows(container);
    expect(all).toContain("Your median of 4 earlier weeks13 tokens");
    expect(all.some((r) => r?.startsWith("This week so far, 14 to 16 Dec"))).toBe(true);
  });

  it("offers the figures under a closed trigger that the keyboard reaches and opens", async () => {
    const user = userEvent.setup();
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks));
    const trigger = screen.getByRole("button", { name: "Figures per week" });
    expect(trigger).toHaveAttribute("aria-expanded", "false");
    // Closed, there is no table and so no scroll container that a browser could make a focus stop.
    expect(screen.queryByRole("table")).toBeNull();
    expect(slot(container, "table-container")).toBeNull();

    await user.tab();
    expect(screen.getByRole("button", { name: "About Context size per prompt" })).toHaveFocus();
    await user.tab();
    expect(trigger).toHaveFocus();
    await user.keyboard("{Enter}");

    expect(trigger).toHaveAttribute("aria-expanded", "true");
    const table = screen.getByRole("table", { name: "Context size per prompt, by week" });
    expect(table.closest(".sr-only")).toBeNull();
    for (const name of ["Week", "Figure", "Sample"])
      expect(within(table).getByRole("columnheader", { name })).toBeInTheDocument();
    expect(within(table).getByRole("rowheader", { name: "Week of 7 Dec" })).toBeInTheDocument();
    expect(container.innerHTML).not.toMatch(/(success|warning)-|data-slot="badge"/);
  });

  it("draws no chart when no week has a value, and keeps the line that says why and the table", async () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [thin(49, 7), thin(50, 12)]));
    expect(slot(container, "series-chart")).toBeNull();
    expect(container.textContent).not.toContain("median");
    expect(slot(container, "empty-line")).toHaveTextContent("too little data, 12 of 20 prompts");
    expect(await openRows(container)).toHaveLength(2);
  });

  it("offers no figures table when it would have no row", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, []));
    expect(slot(container, "empty-line")).toHaveTextContent("No complete week yet.");
    expect(screen.queryByRole("button", { name: "Figures per week" })).toBeNull();
    expect(slot(container, "week-table")).toBeNull();
  });

  it("has no point for the week in progress in the chart data", () => {
    const state = seriesState(contextSize, [...fiveWeeks, current(8, 40, true)]);
    expect(state.chart.points.map((p) => p.weekId)).not.toContain("2026-W51");
  });
});

describe('"This week so far"', () => {
  const states: [string, WeekPoint][] = [
    ["above its minimum", current(18400, 23, true)],
    ["below its minimum", current(null, 3, false)],
  ];

  it("says the week is not compared only on a card that compares", () => {
    const comparing = METRICS.filter((m) => m.kind === "series" && m.showInProgress);
    expect(comparing.some((m) => !m.comparison)).toBe(true);
    for (const entry of comparing) {
      const { container, unmount } = renderCard(entry, seriesView(entry, [...fiveWeeks, current(18400, 40, true)]));
      expect(slot(container, "in-progress"), entry.id).not.toBeNull();
      expect(slot(container, "not-compared") !== null, entry.id).toBe(entry.comparison);
      unmount();
    }
  });

  it.each(states)("%s: shows no difference, arrow, median or colour", (_name, inProgress) => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks, inProgress]));
    const line = slot(container, "in-progress");
    expect(line).not.toBeNull();
    expect(line?.querySelector("svg")).toBeNull();
    expect(line).not.toHaveTextContent(/median|vs |[+\u2212]\d/);
  });

  it.each(states)("%s: has no progress element, meter, size or animation", (_name, inProgress) => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks, inProgress]));
    const line = slot(container, "in-progress") as HTMLElement;
    const all = [line, ...line.querySelectorAll<HTMLElement>("*")];
    expect(line.querySelector("progress, meter")).toBeNull();
    for (const el of all) {
      expect(el.getAttribute("role") ?? "").not.toMatch(/progressbar|meter/);
      for (const attr of ["aria-valuenow", "aria-valuemin", "aria-valuemax", "style"])
        expect(el.hasAttribute(attr)).toBe(false);
      expect(el.getAttribute("class") ?? "").not.toMatch(/animate-|transition/);
    }
    expect(line.textContent).not.toContain("%");
  });

  it.each(states)("%s: shows its final text at once and never counts up", (_name, inProgress) => {
    vi.useFakeTimers();
    const { container } = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks, inProgress]));
    const first = slot(container, "in-progress")?.textContent;
    act(() => {
      vi.advanceTimersByTime(2000);
    });
    expect(slot(container, "in-progress")?.textContent).toBe(first);
  });

  it("uses the same formatter as the complete week", () => {
    const fixture = { have: 3, need: 20, sampleUnit: "prompts" };
    const complete = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks.slice(0, 4), thin(50, 3)]));
    const completeText = slot(complete.container, "empty-line")?.textContent ?? "";
    complete.unmount();
    const progress = renderCard(contextSize, seriesView(contextSize, [...fiveWeeks, current(null, 3, false)]));
    const progressText = slot(progress.container, "in-progress")?.textContent ?? "";
    expect(completeText.endsWith(formatTooLittleData(fixture))).toBe(true);
    expect(progressText.endsWith(formatTooLittleData(fixture))).toBe(true);
  });

  it("is absent for the cards that show one week only, also when the data holds a week in progress", () => {
    for (const id of ["build-test-failures", "effort-rating-share"]) {
      const entry = metric(id);
      expect(entry.showInProgress).toBe(false);
      const { container, unmount } = renderCard(entry, {
        status: "single",
        state: singleWeekState({ kind: "share", week: { weekId: "2026-W50", ratedSessions: 4 } }),
      });
      expect(slot(container, "in-progress")).toBeNull();
      expect(container.textContent).not.toContain("This week so far");
      unmount();
    }
  });

  it("is absent when the card does not show it, even if the series holds a week in progress", () => {
    const state = seriesState(contextSize, [...fiveWeeks, current(5, 40, true)], { showInProgress: false });
    const { container } = renderCard(contextSize, { status: "series", state });
    expect(slot(container, "in-progress")).toBeNull();
  });
});

describe("the build and test card", () => {
  const view = (categories: { category: string; runs: number; failures: number }[]): CardView => ({
    status: "single",
    state: singleWeekState({ kind: "categoryRows", week: { weekId: "2026-W50", categories } }),
  });
  const entry = metric("build-test-failures");

  it("shows the rate and runs of a category at 100 runs, and the others as counts in a closed section", () => {
    const { container } = renderCard(
      entry,
      view([
        { category: "node:test", runs: 200, failures: 10 },
        { category: "dotnet:build", runs: 40, failures: 4 },
      ]),
    );
    expect(slot(container, "category-rows")).toHaveTextContent("Week of 7 Dec");
    expect(container.querySelector('[data-category="node:test"]')).toHaveTextContent("5%, 200 runs");
    const trigger = screen.getByRole("button", { name: "Fewer than 100 runs (1 category)" });
    expect(trigger).toHaveAttribute("aria-expanded", "false");
    expect(slot(container, "category-counts")).toBeNull();
    expect(slot(container, "difference")).toBeNull();
  });

  it("shows counts only, with no percentage, once the section is open", async () => {
    const { container } = renderCard(
      entry,
      view([
        { category: "node:test", runs: 200, failures: 10 },
        { category: "dotnet:build", runs: 40, failures: 4 },
      ]),
    );
    await userEvent.setup().click(screen.getByRole("button", { name: /Fewer than 100 runs/ }));
    const counts = slot(container, "category-counts");
    expect(counts).toHaveTextContent("40 runs, 4 failures");
    expect(counts?.textContent).not.toContain("%");
  });

  it("states the fact, shows no rate and keeps the section closed when no category reaches 100 runs", () => {
    const { container } = renderCard(entry, view([{ category: "node:test", runs: 99, failures: 1 }]));
    expect(slot(container, "empty-line")).toHaveTextContent(
      "No command category reached 100 runs in the week of 7 Dec.",
    );
    expect(container.querySelector("[data-category]")).toBeNull();
    expect(container.textContent).not.toContain("%");
    expect(screen.getByRole("button", { name: /Fewer than 100 runs/ })).toHaveAttribute("aria-expanded", "false");
  });
});

describe("the effort rating share card", () => {
  const entry = metric("effort-rating-share");

  it("has one bar of exactly three segments in the three neutral chart colours, labelled with the rating words", () => {
    const { container } = renderCard(entry, {
      status: "single",
      state: singleWeekState({
        kind: "share",
        week: {
          weekId: "2026-W50",
          ratedSessions: 5,
          sessions: 9,
          counts: { smooth: 3, someFriction: 1, hardGoing: 1 },
        },
      }),
    });
    const segments = [...container.querySelectorAll("[data-segment]")];
    expect(segments.map((s) => s.className)).toStrictEqual(["bg-chart-1", "bg-chart-2", "bg-chart-3"]);
    const card = within(container as HTMLElement);
    for (const word of ["Smooth", "Some friction", "Hard going"]) expect(card.getByText(word)).toBeInTheDocument();
    expect(card.getByText("5 of 9 sessions rated")).toBeInTheDocument();
    expect(lineCount(container)).toBe(0);
  });

  it("shows only the N of 5 rated sessions fact below 5 rated sessions, with no segment", () => {
    const { container } = renderCard(entry, {
      status: "single",
      state: singleWeekState({ kind: "share", week: { weekId: "2026-W50", ratedSessions: 3 } }),
    });
    expect(slot(container, "empty-line")).toHaveTextContent("too little data, 3 of 5 rated sessions");
    expect(container.querySelector("[data-segment]")).toBeNull();
  });
});

describe("the cards that need a line of their own", () => {
  it("gives the permission waits card its setup-figure line and no comparison", () => {
    const permission = metric("permission-waits");
    const { container } = renderCard(permission, seriesView(permission, fiveWeeks));
    expect(container.querySelector('[data-slot="card-description"]')).toHaveTextContent("Setup figure");
    expect(permission.title).toBe("Permission waits per 10 prompts");
  });

  it("describes the Parallel tasks figure as a per-session median, never as a count at once", () => {
    const parallel = metric("parallel-tasks");
    const { container } = renderCard(parallel, seriesView(parallel, fiveWeeks));
    expect(container.querySelector('[data-slot="card-description"]')).toHaveTextContent("per session");
    expect(slot(container, "difference")).not.toBeNull();
  });

  it("shows the median of Context size and never a p90 series", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks));
    expect(lineCount(container)).toBeLessThanOrEqual(2);
    expect(container.textContent).not.toMatch(/p90|percentile/i);
  });
});

/** The text drawn in the chart's SVG, without its style element. */
const chartText = (chart: HTMLElement) => [...chart.querySelectorAll("text")].map((t) => t.textContent).join(" ");

describe("the chart and the empty state", () => {
  it("puts the unit on the axis and labels the median line on the line", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks));
    const chart = slot(container, "series-chart") as HTMLElement;
    expect(chartText(chart)).toContain(contextSize.unit);
    expect(chartText(chart)).toContain("Your median of earlier weeks");
  });

  it("labels no median on a card that does not compare", () => {
    const entry = metric("permission-waits");
    const { container } = renderCard(entry, seriesView(entry, fiveWeeks));
    expect(chartText(slot(container, "series-chart") as HTMLElement)).not.toContain("median");
  });

  it("holds no focus stop inside the chart, which is hidden from assistive technology", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, fiveWeeks));
    const chart = slot(container, "series-chart") as HTMLElement;
    expect(chart.querySelector("svg.recharts-surface")).not.toBeNull();
    expect(chart.querySelectorAll('[tabindex]:not([tabindex="-1"])')).toHaveLength(0);
  });

  it("centres the empty state in the card", () => {
    const { container } = renderCard(contextSize, seriesView(contextSize, [current(18400, 23, true)]));
    const empty = slot(container, "empty-line") as HTMLElement;
    expect(empty).toHaveClass("items-center", "text-center");
  });
});
