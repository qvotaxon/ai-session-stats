import { fireEvent, render, screen, within } from "@testing-library/react";
import { cloneElement, type ReactElement } from "react";
import { describe, expect, it, vi } from "vitest";
import { makeDetail } from "@/common/testSetup/fixtures";
import { formatDateTime } from "@/lib/format";
import { GuardsPanel } from "./GuardsPanel";
import { HooksChart } from "./HooksChart";
import { TimelineChart } from "./TimelineChart";
import { TokenBreakdownChart } from "./TokenBreakdownChart";
import { TokensByModelChart } from "./TokensByModelChart";
import { ToolCallsChart, ToolDurationChart } from "./ToolCharts";

// jsdom has no layout, so the responsive container would give the chart no size and draw nothing to focus.
vi.mock("recharts", async (importOriginal) => {
  const actual = await importOriginal<typeof import("recharts")>();
  return {
    ...actual,
    ResponsiveContainer: ({ children }: { children: ReactElement<{ width?: number; height?: number }> }) =>
      cloneElement(children, { width: 400, height: 240 }),
  };
});

const detail = makeDetail();
const bucket = detail.timeline[0]?.bucketStart;

const charts = [
  {
    title: "Token breakdown",
    element: <TokenBreakdownChart tokens={detail.tokens} />,
    rows: [
      ["Token type", "Tokens"],
      ["Input", "600K"],
      ["Output", "100K"],
      ["Cache read", "500K"],
      ["Cache write", "20K"],
      ["Reasoning", "14.6K"],
      ["Total", "1.2M"],
    ],
  },
  {
    title: "Tokens by model",
    element: <TokensByModelChart models={detail.tokensByModel} />,
    rows: [
      ["Model", "Figure", "Value"],
      ["gpt-5", "Requests", "10"],
      ["gpt-5", "Input", "600K"],
      ["gpt-5", "Output", "100K"],
      ["gpt-5", "Cache read", "500K"],
      ["gpt-5", "Cache write", "20K"],
      ["gpt-5", "Reasoning", "0"],
    ],
    textColumns: 2,
  },
  {
    title: "Tool calls by tool",
    element: <ToolCallsChart tools={detail.toolCalls.byTool} />,
    rows: [
      ["Tool", "Succeeded", "Failed"],
      ["bash", "18", "2"],
    ],
  },
  {
    title: "Average duration by tool",
    element: <ToolDurationChart tools={detail.toolCalls.byTool} />,
    rows: [
      ["Tool", "Avg duration"],
      ["bash", "800 ms"],
    ],
  },
  {
    title: "Hooks by type",
    element: <HooksChart hooks={detail.hooks} />,
    rows: [
      ["Hook type", "Not failed", "Failed", "Avg duration"],
      ["preToolUse", "3", "0", "100 ms"],
    ],
  },
  {
    title: "Guards",
    element: <GuardsPanel guards={detail.guards} />,
    rows: [
      ["Kind", "Count"],
      ["Blocked by hook", "1"],
    ],
  },
  {
    title: "Activity timeline",
    element: <TimelineChart timeline={detail.timeline} />,
    rows: [
      ["Time", "Tool calls", "Hooks", "Guards", "Tokens"],
      [formatDateTime(bucket), "2", "1", "0", "1K"],
    ],
  },
];

/** The chart drawing itself may hold no keyboard stop, and nothing that claims to be an application. */
const expectNoChartStop = (container: HTMLElement) => {
  const drawing = container.querySelector('[data-slot="chart"]');
  expect(drawing?.querySelector("svg")).toBeTruthy();
  expect(drawing?.querySelectorAll('[tabindex]:not([tabindex="-1"])')).toHaveLength(0);
  expect(drawing?.querySelectorAll('[role="application"]')).toHaveLength(0);
};

describe.each(charts)("Usage tab chart: $title", ({ title, element, rows, textColumns = 1 }) => {
  it("is no keyboard stop", () => {
    const { container } = render(element);

    expectNoChartStop(container);
  });

  it("aligns the figures and their headers to the right, and text to the left", () => {
    render(element);

    fireEvent.click(screen.getByRole("button", { name: `Figures for ${title}` }));

    for (const row of within(screen.getByRole("table", { name: `${title}: figures` })).getAllByRole("row")) {
      Array.from(row.children).forEach((cell, index) => {
        expect(cell.classList.contains("text-right")).toBe(index >= textColumns);
      });
    }
  });

  it("has every figure in a table behind a named button, outside the image", () => {
    render(element);

    const trigger = screen.getByRole("button", { name: `Figures for ${title}` });
    expect(trigger.closest('[role="img"]')).toBeNull();

    fireEvent.click(trigger);

    const table = screen.getByRole("table", { name: `${title}: figures` });
    expect(table.closest('[role="img"], [aria-hidden="true"]')).toBeNull();
    const cells = within(table)
      .getAllByRole("row")
      .map((row) => Array.from(row.children, (cell) => cell.textContent));
    expect(cells).toEqual(rows);
  });
});

describe("Usage tab: Guards names table", () => {
  // A box that scrolls is a keyboard stop without a name. jsdom has no layout, so this pins what lets it scroll.
  it("has no scroll box and wraps a long name instead of clipping it", () => {
    const name = "a-made-up-hook-with-a-very-long-name-that-does-not-fit-on-one-line";
    render(<GuardsPanel guards={{ ...detail.guards, items: [{ kind: "blockedHook", name, count: 1 }] }} />);

    const cell = screen.getByRole("cell", { name });
    expect(cell).toHaveClass("whitespace-normal", "wrap-anywhere");
    expect(cell).not.toHaveClass("truncate");
    expect(cell.closest('[class*="max-h-"], [class*="overflow-auto"], [class*="overflow-y-"]')).toBeNull();
  });
});

describe("Usage tab chart: Activity timeline, tokens view", () => {
  it("is no keyboard stop either", () => {
    const { container } = render(<TimelineChart timeline={detail.timeline} />);

    fireEvent.mouseDown(screen.getByRole("tab", { name: "Tokens" }));

    expect(screen.getByRole("tab", { name: "Tokens" })).toHaveAttribute("aria-selected", "true");
    expectNoChartStop(container.querySelector<HTMLElement>('[role="tabpanel"]:not([hidden])') ?? container);
  });
});
