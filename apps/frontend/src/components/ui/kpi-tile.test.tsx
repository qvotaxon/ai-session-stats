import { render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { KpiTile } from "./kpi-tile";

const renderTile = (value: number) =>
  render(
    <dl>
      <KpiTile label="Sessions indexed" value={value} format={(n) => `${n} sessions`} context="all indexed history" />
    </dl>,
  );

const prefersReducedMotion = (reduce: boolean) =>
  vi.spyOn(window, "matchMedia").mockImplementation(
    (query) =>
      ({
        matches: reduce && query === "(prefers-reduced-motion: reduce)",
        media: query,
        addEventListener: () => undefined,
        removeEventListener: () => undefined,
      }) as unknown as MediaQueryList,
  );

describe("KpiTile", () => {
  afterEach(() => vi.restoreAllMocks());

  it("shows the final value at once under reduced motion", () => {
    prefersReducedMotion(true);
    const { container } = renderTile(110);
    expect(container.querySelector("[aria-hidden]")).toBeNull();
    expect(container.querySelector(".sr-only")).toBeNull();
    expect(screen.getByText("110 sessions")).toBeInTheDocument();
    expect(screen.getByText("all indexed history")).toBeInTheDocument();
  });

  it("counts up from 0 on first render, hides the changing number from screen readers, and settles on the value", async () => {
    prefersReducedMotion(false);
    const { container } = renderTile(110);
    expect(container.querySelector("[aria-hidden]")).toHaveTextContent("0 sessions");
    expect(container.querySelector(".sr-only")).toHaveTextContent("110 sessions");
    await waitFor(() => expect(container.querySelector("[aria-hidden]")).toBeNull());
    expect(screen.getByText("110 sessions")).toBeInTheDocument();
  });

  it("shows a refreshed value without counting again", async () => {
    prefersReducedMotion(false);
    const view = renderTile(110);
    await waitFor(() => expect(view.container.querySelector("[aria-hidden]")).toBeNull());
    view.rerender(
      <dl>
        <KpiTile label="Sessions indexed" value={120} format={(n) => `${n} sessions`} context="all indexed history" />
      </dl>,
    );
    expect(screen.getByText("120 sessions")).toBeInTheDocument();
    expect(view.container.querySelector("[aria-hidden]")).toBeNull();
  });

  it("shows a status slot only when it is given", () => {
    prefersReducedMotion(true);
    const view = render(
      <dl>
        <KpiTile label="Tool failures" value={11} format={(n) => `${n}`} context="of 204 tool calls" status="Warning" />
      </dl>,
    );
    expect(screen.getByText("Warning")).toBeInTheDocument();
    view.unmount();
    renderTile(1);
    expect(screen.queryByText("Warning")).not.toBeInTheDocument();
  });
});
