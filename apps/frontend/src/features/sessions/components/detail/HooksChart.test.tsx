import { render, screen } from "@testing-library/react";
import { cloneElement, type ReactElement } from "react";
import { describe, expect, it, vi } from "vitest";
import { HooksChart } from "./HooksChart";

// jsdom has no layout, so the responsive container would give the chart no size and draw no legend.
vi.mock("recharts", async (importOriginal) => {
  const actual = await importOriginal<typeof import("recharts")>();
  return {
    ...actual,
    ResponsiveContainer: ({ children }: { children: ReactElement<{ width?: number; height?: number }> }) =>
      cloneElement(children, { width: 400, height: 128 }),
  };
});

describe("HooksChart", () => {
  it("names the two parts Not failed and Failed, and never calls a run succeeded", () => {
    render(
      <HooksChart
        hooks={{ total: 3, failed: 1, byType: [{ type: "Stop", count: 3, failed: 1, avgDurationMs: 12 }] }}
      />,
    );

    expect(screen.getByText("Runs that failed and runs that did not, with average duration")).toBeInTheDocument();
    expect(screen.getByText("Not failed")).toBeInTheDocument();
    expect(screen.getByText("Failed")).toBeInTheDocument();
    expect(screen.queryByText(/succe/i)).not.toBeInTheDocument();
  });
});
