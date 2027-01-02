import { render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { KpiTile, KpiTileSkeleton } from "./kpi-tile";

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

  it("renders the status row when a status is given, even a false one, and not when there is none", () => {
    prefersReducedMotion(true);
    const withStatus = (status?: React.ReactNode) => (
      <dl>
        <KpiTile label="Tool failures" value={1} format={(n) => `${n}`} context="of 204 tool calls" status={status} />
      </dl>
    );
    const view = render(withStatus("Warning"));
    expect(view.container.querySelector("[data-slot=kpi-tile-status]")).toHaveTextContent("Warning");
    view.rerender(withStatus(false));
    expect(view.container.querySelector("[data-slot=kpi-tile-status]")).toBeEmptyDOMElement();
    view.rerender(withStatus());
    expect(view.container.querySelector("[data-slot=kpi-tile-status]")).toBeNull();
  });

  it("shows the info slot in the label row, after the label", () => {
    prefersReducedMotion(true);
    render(
      <dl>
        <KpiTile
          label="Sessions indexed"
          value={1}
          format={(n) => `${n}`}
          context="all indexed history"
          info={<button type="button">About sessions indexed</button>}
        />
      </dl>,
    );
    const label = screen.getByText("Sessions indexed");
    expect(label.tagName).toBe("DT");
    // The last child node, not the last element: text nodes count, so a slot before the label fails.
    expect(label.lastChild).toContainElement(screen.getByRole("button", { name: "About sessions indexed" }));
  });

  it("adds no element to the label row without an info slot, and the skeleton has no button", () => {
    prefersReducedMotion(true);
    const view = renderTile(1);
    expect(screen.getByText("Sessions indexed").childElementCount).toBe(0);
    view.unmount();
    render(<KpiTileSkeleton />);
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("reserves two lines for the context, so a short context does not change the tile height", () => {
    prefersReducedMotion(true);
    const { container } = renderTile(1);
    expect(container.querySelector("[data-slot=kpi-tile-context]")).toHaveClass("min-h-[2lh]");
  });
});
